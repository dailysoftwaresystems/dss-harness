using System.Collections.Immutable;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The tests that changes of a tree affect, as a view of the graph tells them: each test reached from a change, with the
/// changes that reach it and the path that did; the changes that reach none, with what they did reach; and the doubts,
/// where what a change affects cannot be told, each with why and the tests it adds.
/// </summary>
/// <remarks>
/// <para>
/// It is a relation of its own beside a change's impact (<see cref="GraphRelations.Affected"/>), walked by the same one
/// walk (<see cref="CodebaseContextPack.Walk"/>) to its end, with no cap - over places, not nodes
/// (<see cref="CodebaseAffectedPlaces"/>), as what depends on a node depends on what of it is reached. Each place is gone
/// through once, so it is linear in the places reached and their steps, whatever the changes and the cycles.
/// </para>
/// <para>
/// It knows no language and no runner: what a file's implementation marks in its extract (<see cref="ExtractNode"/>,
/// <see cref="ExtractDynamic"/>) says which declarations are tests, what runs with what and what the graph cannot see, and
/// <see cref="ExtractTest"/> what a runner lists a test by. It picks nothing to run: which unit of a runner's own listing
/// holds a test is that runner's to say.
/// </para>
/// <para>
/// A doubt adds tests and takes none away: those of the projects it names, or every one, where it names none or their
/// tests are none the graph sees (<see cref="Unbounded"/>). A change read in full from which nothing is reached that is a
/// test or a doubt is neither: it is <see cref="Untested"/>, with what it did reach (<see cref="ReachedBy"/>).
/// </para>
/// <para>
/// A view says what reaches a thing as it is, and not what did before a change took it out, or took out what reached it: an
/// export, an override, an import made for every file. So what each change changed was before it is told with the change
/// (<see cref="Before"/>), and one it is not told of is a doubt.
/// </para>
/// </remarks>
public sealed class CodebaseAffected
{
    private readonly CodebaseGraphQueries _queries;
    private readonly CodebaseAffectedPlaces _places;

    /// <summary>The walk from each change.</summary>
    private readonly CodebaseAffectedWalk _walk;

    /// <summary>The walk from each doubt, of the projects it names.</summary>
    private readonly CodebaseAffectedWalk _doubted;

    /// <summary>The order of each change.</summary>
    private readonly Dictionary<GraphAffecting, int> _orders = [];

    /// <summary>The place of each test reached by either walk.</summary>
    private readonly Dictionary<(string Id, string? RunBy), string> _runs;

    /// <summary>Those of the tests a change reaches.</summary>
    private readonly HashSet<string> _reached;

    /// <summary>The ids of <see cref="Programs"/>.</summary>
    private readonly HashSet<string> _programs;

    /// <summary>How each doubt was met.</summary>
    private readonly Dictionary<GraphAffectedDoubt, DoubtMet> _met = [];

    /// <summary>The changes that reach each test and each place a doubt was met at.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<GraphAffecting>>> _changesOf;

    /// <summary>The doubts that reach each test of their projects.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<GraphAffectedDoubt>>> _doubtsOf;

    /// <summary><see cref="Known"/>, walked once, where it is asked of.</summary>
    private readonly Lazy<IReadOnlyList<GraphAffectedTest>> _known;

    /// <summary>The records given that were made by another build of the graph: kept as none, and said of each change they told (<see cref="Unheld"/>).</summary>
    private readonly IReadOnlyList<GraphBefore> _theirs;

    private CodebaseAffected(CodebaseGraphQueries queries, IReadOnlyList<GraphAffecting> changes, IReadOnlyList<GraphBefore> before, IReadOnlyList<GraphAffectedDoubt> untold)
    {
        _queries = queries;
        Changes = changes;

        // A record of another build is kept as none: its places may name what this build never made.
        _theirs = [.. before.Where(one => !one.OfThisBuild())];
        _places = new CodebaseAffectedPlaces(queries, [.. before.Where(one => one.OfThisBuild())]);
        _walk = new CodebaseAffectedWalk(_places, [.. changes.Select(_places.Began)]);

        for (var order = 0; order < changes.Count; order++)
        {
            _orders.TryAdd(changes[order], order);
        }

        var met = Met(untold);

        // A program doubt whose project, and every project built on it, holds no test the graph sees has nothing to run: no
        // test of them can run the program - a project kept only to build it first - and the only key or path that could
        // say otherwise is the one no linked code names. Kept, it would leave every leg whole for nothing; it is passed over.
        var programs = met.Where(one => one.Doubt.Kind == GraphAffectedDoubts.Program).ToList();

        if (programs.Count > 0)
        {
            var probe = new CodebaseAffectedWalk(_places, [.. programs.Select(one => one.Doubt.Projects.Select(CodebaseAffectedPlaces.OfDoubt).ToList())]);
            var testing = probe.Reaching(probe.Reached.Where(IsRun).ToHashSet(StringComparer.Ordinal));
            var idle = programs.Where((_, order) => !testing.Contains(order)).Select(one => one.Doubt).ToHashSet();

            met = [.. met.Where(one => !idle.Contains(one.Doubt))];
        }

        foreach (var one in met)
        {
            _met.Add(one.Doubt, one);
        }

        Doubts = [.. met.Select(one => one.Doubt)];
        _doubted = new CodebaseAffectedWalk(_places, [.. Doubts.Select(doubt => doubt.Projects.Select(CodebaseAffectedPlaces.OfDoubt).ToList())]);

        var added = _doubted.Reached.Where(IsListed).ToHashSet(StringComparer.Ordinal);
        var bounded = _doubted.Reaching(added);
        Unbounded = [.. Doubts.Where((_, order) => !bounded.Contains(order))];

        _reached = _walk.Reached.Where(IsListed).ToHashSet(StringComparer.Ordinal);
        _runs = _reached.Union(added).ToDictionary(place => _places.RunOf(OfPlace(place)), place => place);
        Tests = [.. _walk.Reached.Where(_reached.Contains).Select(TestAt)];
        DoubtTests = [.. _doubted.Reached.Where(place => added.Contains(place) && !_reached.Contains(place)).Select(TestAt)];

        var ends = met.Select(one => one.Place).OfType<string>().Concat(_reached).ToHashSet(StringComparer.Ordinal);
        var reaching = _walk.Reaching(ends).Concat(met.Select(one => one.Changes).Distinct<IReadOnlyList<int>>(ReferenceEqualityComparer.Instance).SelectMany(changes => Work.Each(changes))).ToHashSet();
        Untested = [.. changes.Where((_, order) => !reaching.Contains(order))];

        Programs =
        [
            .. _walk.Reached
                .Select(CodebaseAffectedPlaces.Parsed)
                .Where(place => place.As == CodebaseAffectedPlaces.Declaration && queries.PartsOf(place.Of).Any(part => part.Node.Entry))
                .Select(place => place.Of),
        ];

        _programs = Programs.ToHashSet(StringComparer.Ordinal);
        _changesOf = new(() => _walk.SourcesOf(ends, Changes));
        _doubtsOf = new(() => _doubted.SourcesOf(added, Doubts));

        // Every test the tree holds is below its root: one walk from there, each place once, so it is linear in the tests,
        // the folders and the types that run them.
        _known = new(() =>
        [
            .. new CodebaseAffectedWalk(_places, [[CodebaseAffectedPlaces.OfEveryTest()]]).Reached
                .Where(place => IsListed(place) && !_runs.ContainsKey(_places.RunOf(OfPlace(place))))
                .Select(TestAt),
        ]);
    }

    /// <summary>What was asked of, in its order.</summary>
    public IReadOnlyList<GraphAffecting> Changes { get; }

    /// <summary>Each test a change reaches, once for each type that runs it, best first.</summary>
    public IReadOnlyList<GraphAffectedTest> Tests { get; }

    /// <summary>Each doubt, once: those the changes meet themselves first, then those the walk met, best first.</summary>
    public IReadOnlyList<GraphAffectedDoubt> Doubts { get; }

    /// <summary>Each test the doubts add to <see cref="Tests"/>: the others of the projects they name, and of those built on them.</summary>
    public IReadOnlyList<GraphAffectedTest> DoubtTests { get; }

    /// <summary>
    /// Each other test the view holds - one neither a change reaches nor a doubt adds - once for each type that runs it: with
    /// <see cref="Tests"/> and <see cref="DoubtTests"/>, every test the graph knows, which a runner's listing is read against,
    /// for a unit of it none of them is held by is one the graph does not know, so whether the changes reach it is not
    /// known. A test made in a function nothing linked calls is none of them: the file it runs in is not known.
    /// </summary>
    public IReadOnlyList<GraphAffectedTest> Known => _known.Value;

    /// <summary>
    /// The doubts no test of a project answers - each that names no project, and each whose projects' tests are none the
    /// graph sees: where there is one, every test is in doubt.
    /// </summary>
    public IReadOnlyList<GraphAffectedDoubt> Unbounded { get; }

    /// <summary>Each change that reaches no test and meets no doubt.</summary>
    public IReadOnlyList<GraphAffecting> Untested { get; }

    /// <summary>
    /// The declarations reached that a program begins at (<see cref="ExtractNode.Entry"/>), by id, best first: where a
    /// runner runs a program whole under a name no source says, the programs to run.
    /// </summary>
    public IReadOnlyList<string> Programs { get; }

    /// <summary>The tests <paramref name="changes"/> affect, as <paramref name="queries"/>' view - the tree with every one of them made - says them.</summary>
    /// <param name="queries">The view.</param>
    /// <param name="changes">The changes; none is no change.</param>
    /// <param name="before">
    /// What they changed was before (<see cref="Before"/>): one for all of them, or one for each time some were made. Each
    /// change is one of these, what it adds among them, or is in doubt. One made by another build of the graph
    /// (<see cref="GraphBefore.OfThisBuild"/>) is kept as none: each change it told is `unheld`, saying which build told
    /// it, so more tests run and never fewer. A step one keeps from a place the view still holds to a place it does not
    /// hold, which no change names, is a doubt said, never dropped; from a declaration the batch took out, it is held.
    /// </param>
    public static CodebaseAffected Of(CodebaseGraphQueries queries, IReadOnlyList<GraphAffecting> changes, IReadOnlyList<GraphBefore> before)
        => Of(queries, changes, before, []);

    /// <summary>
    /// The tests <paramref name="changes"/> affect, as <paramref name="queries"/>' view says them, with
    /// <paramref name="untold"/>: what the view cannot see of what changed.
    /// </summary>
    /// <param name="queries">The view.</param>
    /// <param name="changes">The changes; none is no change.</param>
    /// <param name="before">What they changed was before (<see cref="Before"/>), as <see cref="Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore})"/> takes it.</param>
    /// <param name="untold">
    /// The doubts of what changed that could not be told, so the view cannot see (<see cref="GraphAffectedDoubts.Untold"/>):
    /// each met by the changes in the file it names - by every one, where it names none (an empty path) - and walked as each
    /// doubt is, so it adds the tests of its projects, or leaves every test in doubt where it names none. One that none of
    /// the changes meets is in <see cref="Doubts"/> all the same: with no change, they are all there is.
    /// </param>
    public static CodebaseAffected Of(CodebaseGraphQueries queries, IReadOnlyList<GraphAffecting> changes, IReadOnlyList<GraphBefore> before, IReadOnlyList<GraphAffectedDoubt> untold)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(untold);

        return new CodebaseAffected(queries, changes, before, untold);
    }

    /// <summary>
    /// What <paramref name="changes"/>, made together, changed was before them, as far as it is so no more: each step from
    /// it, and from a set of files it was in, that <paramref name="before"/> says and <paramref name="after"/> does not,
    /// and each doubt there. It is kept with the changes, since no later view can say it, and is small where they changed
    /// little of that: what still holds is each later view's to say.
    /// </summary>
    /// <remarks>
    /// Each declaration a change names is asked of with all it declares, and each file one names with all its declarations,
    /// for a type's own lines and a file's decide what reaches those; each once, however many changes it is of. A doubt is
    /// asked of every type built on one of them too, which what it is built on says how other code finds: those either view
    /// says are built on it, for a base may be one the changes add.
    /// </remarks>
    /// <param name="before">The view of the tree without the changes.</param>
    /// <param name="after">The view of the tree with them.</param>
    /// <param name="changes">The changes: of what they changed, of what they took out, and of what they added.</param>
    public static GraphBefore Before(CodebaseGraphQueries before, CodebaseGraphQueries after, IReadOnlyList<GraphAffecting> changes)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(changes);

        var (then, now) = (new CodebaseAffectedPlaces(before, []), new CodebaseAffectedPlaces(after, []));
        var wide = new WideGone(before, after);
        var steps = new Dictionary<string, IReadOnlyList<GraphStep>>(StringComparer.Ordinal);
        var doubts = new Dictionary<string, GraphAffectedDoubt>(StringComparer.Ordinal);
        var asked = new HashSet<string>(StringComparer.Ordinal);

        // What reads a set of files is told by the set, which none of them may be in any more, nor any file at all; and
        // what generated code reads one by, by that, which none may read any more.
        var places = Walk.Visit(
            before.Affecting.ChangedBy(changes).SelectMany(then.Of),
            place => place,
            place => then.Steps(place).Select(step => step.To).Where(to => IsReading(to) || before.IsSet(OfPlace(to))),
            comparer: StringComparer.Ordinal);

        foreach (var place in places)
        {
            var known = !IsReading(place) && after.KindOfNode(OfPlace(place)) is null ? [] : now.Steps(place).Select(step => step.To).ToHashSet(StringComparer.Ordinal);
            var gone = then.Steps(place).Where(step => !IsRun(step.To) && !known.Contains(step.To)).ToList();

            if (gone.Count > 0)
            {
                steps[place] = gone;
            }

            asked.UnionWith(gone.Select(step => step.To).Prepend(place));
        }

        asked.UnionWith(new[] { before, after }.SelectMany(view => view.Affecting.FoundWith(view.Affecting.ChangedBy(changes))).SelectMany(then.Of));

        foreach (var at in asked)
        {
            if (UnlinkedAt(before, at) is { } doubt && (UnlinkedAt(after, at) is not { } still || !Covers(still, doubt)))
            {
                doubts[at] = doubt;
            }
        }

        return new GraphBefore([.. changes.Distinct().Select(Was)], steps, doubts) { Revision = CodeGraphLinker.Revision, Extractors = GraphBefore.ThisBuild };

        GraphWas Was(GraphAffecting change)
        {
            var begins = now.Began(change).Select(step => step.To).ToHashSet(StringComparer.Ordinal);
            var met = MetBy(after, change).ToList();

            return new GraphWas(
                change,
                IsHeld(before, change),
                [.. then.Began(change).Where(step => !begins.Contains(step.To))],
                [.. MetBy(before, change).Where(doubt => !met.Exists(still => still.Kind == doubt.Kind && Covers(still, doubt))), .. wide.Of(change)]);
        }
    }

    /// <summary>The changes that reach <paramref name="test"/>, one list for every test the same ones reach; none where only a doubt adds it.</summary>
    /// <param name="test">One of <see cref="Tests"/> or <see cref="DoubtTests"/>.</param>
    public IReadOnlyList<GraphAffecting> ChangesOf(GraphAffectedTest test) => _changesOf.Value.GetValueOrDefault(PlaceOf(test), []);

    /// <summary>The changes that meet <paramref name="doubt"/>, themselves or by what they reach.</summary>
    /// <param name="doubt">One of <see cref="Doubts"/>.</param>
    public IReadOnlyList<GraphAffecting> ChangesOf(GraphAffectedDoubt doubt)
    {
        var met = MetOf(doubt);
        return [.. met.Changes.Select(order => Changes[order]).Concat(met.Place is null ? [] : _changesOf.Value[met.Place]).Distinct().OrderBy(change => _orders[change])];
    }

    /// <summary>The doubts whose projects' tests <paramref name="test"/> is one of, whether or not a change reaches it too: one list for every test the same ones add.</summary>
    /// <param name="test">One of <see cref="Tests"/> or <see cref="DoubtTests"/>.</param>
    public IReadOnlyList<GraphAffectedDoubt> DoubtsOf(GraphAffectedTest test) => _doubtsOf.Value.GetValueOrDefault(PlaceOf(test), []);

    /// <summary>
    /// The best path to <paramref name="test"/>: from a change where one reaches it, else from the doubt that adds it - each
    /// node on it once, with how it stands to the one before.
    /// </summary>
    /// <param name="test">One of <see cref="Tests"/> or <see cref="DoubtTests"/>.</param>
    public IReadOnlyList<GraphAffectedStep> PathOf(GraphAffectedTest test)
    {
        var place = PlaceOf(test);

        if (_reached.Contains(place))
        {
            return PathTo(place);
        }

        var (order, steps) = _doubted.WayTo(place);
        var doubt = Doubts[order];
        return Said(StepOf(doubt.Id ?? CodeGraphIds.FileId(doubt.Path), doubt.Why), steps);
    }

    /// <summary>
    /// The best path to <paramref name="doubt"/>, from a change that meets it: that change alone, where it does itself; none
    /// where no change meets it, as none may a doubt given of what could not be told.
    /// </summary>
    /// <param name="doubt">One of <see cref="Doubts"/>.</param>
    public IReadOnlyList<GraphAffectedStep> PathOf(GraphAffectedDoubt doubt)
    {
        var met = MetOf(doubt);
        return met.Place is { } place ? PathTo(place) : met.Changes is [var first, ..] ? [StepOf(Changes[first])] : [];
    }

    /// <summary>The best path to <paramref name="program"/>, from a change that reaches it.</summary>
    /// <param name="program">One of <see cref="Programs"/>.</param>
    public IReadOnlyList<GraphAffectedStep> PathOf(string program)
    {
        ArgumentNullException.ThrowIfNull(program);

        return _programs.Contains(program)
            ? PathTo(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Declaration, program))
            : throw new ArgumentOutOfRangeException(nameof(program), program, "Not a program the changes reach.");
    }

    /// <summary>Everything <paramref name="change"/> reaches, the nearest first: each node once, but for the change itself, with how it stands to the one it was reached from.</summary>
    /// <param name="change">One of <see cref="Changes"/>.</param>
    public IReadOnlyList<GraphAffectedStep> ReachedBy(GraphAffecting change)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (!_orders.TryGetValue(change, out var order))
        {
            throw new ArgumentOutOfRangeException(nameof(change), change, "Not a change that was asked of.");
        }

        var first = StepOf(change);
        var seen = new HashSet<string>(StringComparer.Ordinal) { first.Id };
        var reached = new List<GraphAffectedStep>();

        // What each place is named by where it is a node's, and what the one it is reached from is where it is none's.
        var named = new Dictionary<string, GraphAffectedStep>(StringComparer.Ordinal);

        foreach (var (from, step) in _walk.From(order))
        {
            var before = named.GetValueOrDefault(from, first);
            named[step.To] = Onward(before, step) ?? before;

            if (seen.Add(named[step.To].Id))
            {
                reached.Add(named[step.To]);
            }
        }

        return reached;
    }

    /// <summary>Whether <paramref name="queries"/>' view holds what <paramref name="change"/> names: its declaration, or its file where it names none.</summary>
    private static bool IsHeld(CodebaseGraphQueries queries, GraphAffecting change)
        => change.Id is { } id ? queries.KindOfNode(id) is not null : queries.Files.ContainsKey(change.Path);

    /// <summary>Whether <paramref name="doubt"/> adds every test <paramref name="other"/> does: each project's that one names, or, naming none, all there are.</summary>
    private static bool Covers(GraphAffectedDoubt doubt, GraphAffectedDoubt other)
        => doubt.Projects.Count == 0 || (other.Projects.Count > 0 && !other.Projects.Except(doubt.Projects, StringComparer.Ordinal).Any());

    private static bool IsRun(string place) => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Run;

    /// <summary>Whether <paramref name="place"/> is of a test a runner's unit may be told to hold: one whose file it runs in is known (<see cref="Unplaced"/>).</summary>
    private bool IsListed(string place) => IsRun(place) && Unplaced(place) is null;

    /// <summary>
    /// The test <paramref name="place"/> is of, where it is made in a function nothing linked calls, so the file it runs in is
    /// not known (<see cref="CodebaseAffectedIndex.CalledIn"/>): a doubt, and no test listed; null for any other place.
    /// </summary>
    private string? Unplaced(string place)
        => IsRun(place) && _places.RunOf(OfPlace(place)) is (var test, null) && _queries.Affecting.CalledIn(test) is [] ? test : null;

    private static bool IsReading(string place) => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Reading;

    private static string OfPlace(string place) => CodebaseAffectedPlaces.Parsed(place).Of;

    private string PlaceOf(GraphAffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return _runs.TryGetValue((test.Id, test.RunBy), out var place) ? place : throw new ArgumentOutOfRangeException(nameof(test), test, "Not a test the changes or a doubt reach.");
    }

    private DoubtMet MetOf(GraphAffectedDoubt doubt)
    {
        ArgumentNullException.ThrowIfNull(doubt);

        return _met.TryGetValue(doubt, out var met) ? met : throw new ArgumentOutOfRangeException(nameof(doubt), doubt, "Not a doubt the changes meet.");
    }

    // ---- The tests ----

    /// <summary>The test at <paramref name="place"/>, with what says which unit of a runner's listing holds it.</summary>
    private GraphAffectedTest TestAt(string place)
    {
        var (id, type) = _places.RunOf(OfPlace(place));
        var (path, node) = _queries.PartsOf(id).First(part => part.Node.Listed is not null);
        var around = new List<ExtractNode>();

        for (var at = type; at is not null && _queries.KindOfNode(at) == CodeNodeKinds.Type; at = _queries.Affecting.Holder(around[^1]))
        {
            around.Add(_queries.PartsOf(at)[0].Node);
        }

        return new GraphAffectedTest(id, node.Listed!, node.Qualified.Whole(), path, node.Start, node.End)
        {
            RunBy = type,
            Types = [.. around.Select(one => one.Name).Reverse()],
            Scope = (around.Count > 0 ? around[^1] : node).Scope?.Whole(),
            Files = type is not null ? [.. _queries.PartsOf(type).Select(part => part.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
                : _queries.Affecting.CalledIn(id) is { Count: > 0 } calling ? calling
                : [path],
        };
    }

    // ---- The doubts ----

    /// <summary>
    /// Each doubt the changes meet, one of a kind for a file or a declaration, of all its projects: those of the changes
    /// themselves, then those given of what could not be told (<paramref name="untold"/>) - each met by the changes in its
    /// file, or by every one where it names none - and then those of what they reach, as it is and as it was before. One met
    /// both ways is met by the changes themselves, and by each that reaches it. A step a record keeps from a place the view
    /// still holds to a place it does not hold is one too (<see cref="Lost"/>), where it is a loss to tell of
    /// (<see cref="Unknown"/>); from a declaration, a file or a set the batch took out it is held, the record's own.
    /// </summary>
    private List<DoubtMet> Met(IReadOnlyList<GraphAffectedDoubt> untold)
    {
        // A mark that may load or run any file of its projects is met once the batch, with every change below them, as the
        // first change to meet it does - never once a change.
        var wide = new WideMeeting(_queries, Changes);
        var itself = Changes
            .SelectMany((change, order) => Unheld(change).Concat(MetBy(_queries, change)).Select(doubt => new DoubtMet(doubt, [order], null))
                .Concat(wide.FirstMetBy(order).Select(met => new DoubtMet(met.Doubt, met.Changes, null)))
                .Concat(_places.Was(change).SelectMany(was => was.Doubts).Select(Held).Select(doubt => new DoubtMet(doubt, [order], null))));

        // Alike ones are one before their changes are listed, so each list is made once for each doubt it ends in.
        var inFile = Changes.Select((change, order) => (change.Path, Order: order)).ToLookup(one => one.Path, one => one.Order, StringComparer.Ordinal);
        IReadOnlyList<int> every = [.. Enumerable.Range(0, Changes.Count)];
        var given = untold
            .GroupBy(doubt => (doubt.Kind, doubt.Path, doubt.Id))
            .Select(alike => new DoubtMet(
                alike.First() with { Projects = Together([.. alike.Select(doubt => doubt.Projects)]) },
                alike.Key.Path.Length == 0 ? every : [.. inFile[alike.Key.Path]],
                null));

        var reached = _walk.Reached
            .SelectMany(place => MetAt(place).Concat(_places.DoubtsBefore(place).Select(Held)).Concat(LostBefore(place))
                .Select(doubt => new DoubtMet(doubt, [], place)));

        return [.. itself.Concat(given).Concat(reached)
            .GroupBy(met => (met.Doubt.Kind, met.Doubt.Path, met.Doubt.Id))
            .Select(alike => new DoubtMet(
                alike.First().Doubt with { Projects = Together([.. alike.Select(met => met.Doubt.Projects)]) },
                Shared(alike),
                alike.Select(met => met.Place).FirstOrDefault(place => place is not null)))];

        // The changes of alike ones, each once, in the order they are met: the one list they share where they share one, as
        // every change below a mark's projects does - so a list is copied only where two lists are joined.
        static IReadOnlyList<int> Shared(IEnumerable<DoubtMet> alike)
        {
            var lists = alike.Select(met => met.Changes).Where(changes => changes.Count > 0).Distinct<IReadOnlyList<int>>(ReferenceEqualityComparer.Instance).ToList();
            return lists switch
            {
                [] => [],
                [var one] => one,
                _ => [.. Work.Each(lists.SelectMany(changes => changes)).Distinct()],
            };
        }

        // Each step a record keeps from a place the view still holds to a place it does not hold, where it is a loss to tell of.
        IEnumerable<GraphAffectedDoubt> LostBefore(string place)
        {
            var node = _places.NodeOf(place);

            // What the batch took out is held: the steps kept from a declaration, a file or a set the view holds no more are
            // the record's own, and where they lead is that of the change that names them to tell.
            if ((node ?? CodebaseAffectedPlaces.SetOf(place)) is { } own && _queries.KindOfNode(own) is null)
            {
                return [];
            }

            var change = Changes.FirstOrDefault(one => one.Id == node && node is not null);
            return _places.LostBefore(place).Where(Unknown).Select(step => Lost(change?.Path ?? FileOf(place), node, step));
        }

        // One that names no project is of every test, whatever one alike with it names.
        static IReadOnlyList<string> Together(IReadOnlyList<IReadOnlyList<string>> projects)
            => projects.Any(of => of.Count == 0) ? [] : [.. projects.SelectMany(of => of).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // A project the old side was in that this one does not hold says nothing of which tests to run.
        GraphAffectedDoubt Held(GraphAffectedDoubt doubt)
            => doubt with { Projects = [.. doubt.Projects.Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Project)] };
    }

    /// <summary>
    /// The doubt of <paramref name="change"/> where nothing says what reached what it changed before it, or neither this
    /// view nor the one before it holds that, as none does of a file the graph is told to leave out; and where only a
    /// record of another build of the graph said it (<see cref="GraphBefore.OfThisBuild"/>), which says which.
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> Unheld(GraphAffecting change)
    {
        var was = _places.Was(change).ToList();
        var held = IsHeld(_queries, change);

        if (was.Count > 0 && (held || was.Exists(one => one.Held)))
        {
            yield break;
        }

        var theirs = _theirs.Where(one => one.Changes.Any(seen => seen.Change == change)).ToList();
        var why = theirs.Count == 0 ? "what reached it before is not known"
            : $"what reached it before was told by a record of another build of the graph ({string.Join("; ", theirs.Select(Another))}) and is not known here";

        yield return new GraphAffectedDoubt(
            GraphAffectedDoubts.Unheld,
            change.Path,
            (held ? string.Empty : change.Id is null ? "the graph holds no such file, and " : "the graph holds no such declaration, and ") + why)
        {
            Id = change.Id,
            Projects = _queries.Affecting.ProjectsOf(change.Path),
        };

        static string Another(GraphBefore one)
            => one.Revision == 0 && one.Extractors.Count == 0 ? "a record that names no build"
                : $"linker's revision {one.Revision.ToString(CultureInfo.InvariantCulture)}, extractors {string.Join(", ", one.Extractors)}";
    }

    /// <summary>
    /// Whether a step a record keeps from a place the view holds to a place it does not hold is a loss to tell of
    /// (<see cref="Lost"/>): not one to a place a change of the batch names, which is that change's to tell - a batch
    /// lists each declaration it took out as a change of its own.
    /// </summary>
    private bool Unknown(GraphStep step) => !Changes.Any(other => other.Id == CodebaseAffectedPlaces.Parsed(step.To).Of);

    /// <summary>
    /// The doubt that a step a record keeps from what is at <paramref name="path"/> (<paramref name="id"/>) led to
    /// <paramref name="step"/>'s place, which this view does not hold: what reached it by that step is not known.
    /// </summary>
    private GraphAffectedDoubt Lost(string path, string? id, GraphStep step)
        => new(GraphAffectedDoubts.Unheld, path, $"before, a step from it led to '{step.To}', and this view holds no such place, so what reached it by that step is not known")
        {
            Id = id,
            Projects = _queries.Affecting.ProjectsOf(path),
        };

    /// <summary>The file the place <paramref name="place"/> is of: a declaration's, a file's, or what else it is named by, which names no project.</summary>
    private string FileOf(string place)
    {
        var of = CodebaseAffectedPlaces.Parsed(place).Of;
        return CodeGraphIds.PathOf(of) is { } path ? path : _queries.PartsOf(of) is [{ } first, ..] ? first.Path : of;
    }

    /// <summary>The doubt at <paramref name="place"/>, where the graph does not hold all that leads on from there; none where it does.</summary>
    private IEnumerable<GraphAffectedDoubt> MetAt(string place)
    {
        var (@as, of) = CodebaseAffectedPlaces.Parsed(place);

        if (Unplaced(place) is { } test && _queries.PartsOf(test) is [var part, ..])
        {
            yield return new GraphAffectedDoubt(GraphAffectedDoubts.Unlinked, part.Path, "it is a test made in a function nothing linked calls, so the file that runs it is not known")
            {
                Id = test,
                Projects = _queries.Affecting.ProjectsOf(part.Path),
            };
        }
        else if (@as == CodebaseAffectedPlaces.Generated)
        {
            var path = CodeGraphIds.PathOf(of)!;
            var (by, name) = CodebaseAffectedPlaces.Parsed(_walk.CameFrom(place));
            var does = by == CodebaseAffectedPlaces.Reading ? $"reads {CodeGraphIds.PathOf(name) ?? CodeFileSet.Of(name).Said}" : $"names {name}";

            yield return new GraphAffectedDoubt(GraphAffectedDoubts.Generated, path, $"it is generated code, which the graph does not link, and it {does}") { Projects = _queries.Affecting.ProjectsOf(path) };
        }
        else if (UnlinkedAt(_queries, place) is { } unlinked)
        {
            yield return unlinked;
        }

        // The tests below a folder a configuration names outside its own run with what it loads: whatever reaches it - what
        // it loads among them, wherever that lives - is in doubt for them, as a change below its projects' folders is.
        if (@as == CodebaseAffectedPlaces.Content && CodeGraphIds.PathOf(of) is { } file)
        {
            foreach (var wide in _queries.Affecting.WideIn(file).Where(mark => mark.Mark.Folder is not null))
            {
                yield return Doubt(wide);
            }
        }

        foreach (var unfound in UnfoundAt(@as, of))
        {
            yield return unfound;
        }
    }

    /// <summary>
    /// Where the place of <paramref name="as"/> and <paramref name="of"/> is a declaration a program begins at
    /// (<see cref="ExtractNode.Entry"/>), the doubts of each project that builds the program's to run it: one where it gives
    /// no key a path to it is found by (<see cref="ExtractRun.Key"/>); one for each key it gives that nothing the graph links
    /// names; and one for each task of it that names no target where the program's project's default targets cannot be told
    /// to build it (<see cref="ExtractRun.ByDefault"/>). Which of its tests run the program as a process, which no edge says,
    /// is not known there, so they all may.
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> UnfoundAt(string @as, string of)
    {
        if (@as != CodebaseAffectedPlaces.Declaration)
        {
            yield break;
        }

        var programs = _queries.PartsOf(of).Where(part => part.Node.Entry).SelectMany(part => _queries.Affecting.ProjectsOf(part.Path)).Distinct(StringComparer.Ordinal);

        foreach (var program in programs)
        {
            foreach (var (runner, keys, untold) in _queries.Affecting.ProgramRunnersOf(program))
            {
                var built = NameOf(program);
                var path = _queries.PartsOf(runner)[0].Path;

                // Each key is a way to the program of its own: one code names says nothing of another a test may read by a
                // name its code makes.
                IEnumerable<string> whys = keys.Count == 0
                    ? [$"it builds what {built} builds to run it, and gives no key of its own a path to that is found by, so which of its tests run it is not known"]
                    : keys
                        .Where(key => _places.Steps(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Located, key)).Count == 0)
                        .Select(key => $"it builds what {built} builds to run it, and nothing the graph links names {NameOf(key)}, a key it gives a path to that under, so which of its tests run it is not known");

                foreach (var why in whys.Concat(untold.Select(task => $"it builds what {built} builds to run it, and {task}, so which of its tests run it is not known")))
                {
                    yield return new GraphAffectedDoubt(GraphAffectedDoubts.Program, path, why) { Projects = [runner] };
                }
            }
        }
    }

    /// <summary>The doubt at <paramref name="place"/>, as <paramref name="queries"/>' view says it, where something the graph does not link may be what makes or calls what it is of; null where none may.</summary>
    private static GraphAffectedDoubt? UnlinkedAt(CodebaseGraphQueries queries, string place)
        => CodebaseAffectedPlaces.Parsed(place) is not (CodebaseAffectedPlaces.Type or CodebaseAffectedPlaces.Declaration, var id) || queries.Affecting.Unlinked(id) is not { } why
            ? null
            : new GraphAffectedDoubt(GraphAffectedDoubts.Unlinked, queries.PartsOf(id)[0].Path, why)
            {
                Id = id,
                Projects = [.. queries.PartsOf(id).SelectMany(part => queries.Affecting.ProjectsOf(part.Path)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            };

    /// <summary>
    /// The doubts <paramref name="change"/> is itself, as <paramref name="queries"/>' view says them of its file: where it
    /// does not hold what is in it, and where the change may be of what of it was not read - of what stands in its
    /// declaration, or, where the view holds no such one, anywhere in the file, which may hold its code still.
    /// </summary>
    private static IEnumerable<GraphAffectedDoubt> MetBy(CodebaseGraphQueries queries, GraphAffecting change)
    {
        var (path, id) = (change.Path, change.Id);

        if (!queries.Files.TryGetValue(path, out var entry))
        {
            yield break;
        }

        switch (entry.State)
        {
            case CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Listed when queries.IsUnheld(path) || queries.ExtractOf(path) is null:
                yield return Doubt(GraphAffectedDoubts.NotRead, "the graph holds it as read, and what was read does not read back");
                yield break;

            case CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Listed:
                break;

            case CodeFileStates.Generated:
                yield return Doubt(GraphAffectedDoubts.NotRead, "it is generated code, which the graph does not link");
                yield break;

            // What is in a binary file is nothing but what reads it.
            case CodeFileStates.Binary:
                yield break;

            // What it stands for is elsewhere, so the projects around it say nothing of it.
            case CodeFileStates.Link or CodeFileStates.Submodule:
                yield return Doubt(GraphAffectedDoubts.NotRead, $"it is a {entry.State}, which the graph does not follow") with { Projects = [] };
                yield break;

            default:
                yield return Doubt(GraphAffectedDoubts.NotRead, entry.Why is { } why ? $"the graph could not read it: {why}" : $"the graph holds it {entry.State}");
                yield break;
        }

        var extract = queries.ExtractOf(path)!;

        // Nothing says what builds code nothing reads, nor which tests are its.
        if (extract.Unread is { } language)
        {
            yield return Doubt(GraphAffectedDoubts.UnreadLanguage, $"it is {language}, which no implementation of the graph reads, nor its tests") with { Projects = [] };
        }
        else if (entry.State == CodeFileStates.Listed && CodeGraphExtractors.OfThisBuild.ClaimantsOf(path) is { Count: > 0 } claimed)
        {
            yield return Doubt(GraphAffectedDoubts.UnreadLanguage, $"codebaseGraph.languages leaves out what would read it: {string.Join(" or ", claimed.Select(claim => claim.Extractor.Language))}") with { Projects = [] };
        }

        var unread = (id is null ? [] : queries.PartsOf(id))
            .Where(part => part.Path == path)
            .Select(part => (part.Node.Start, part.Node.End))
            .DefaultIfEmpty((Start: 1, End: int.MaxValue))
            .Select(span => queries.Affecting.Unread(path, span.Start, span.End))
            .Where(marks => marks.Count > 0)
            .ToList();

        if (unread.Select(marks => marks[0]).MinBy(mark => mark.Line) is { } first)
        {
            var line = first.Line.ToString(CultureInfo.InvariantCulture);
            var count = unread.Sum(marks => marks.Count);

            yield return Doubt(GraphAffectedDoubts.UnreadCode, count == 1
                ? $"line {line} is not read in full: {first.Why}"
                : $"{ReportText.Counted(count, "place")} of it are not read in full, the first on line {line}: {first.Why}");
        }

        GraphAffectedDoubt Doubt(string kind, string why) => new(kind, path, why) { Projects = queries.Affecting.ProjectsOf(path) };
    }

    /// <summary>
    /// Whether <paramref name="queries"/>' view reads what <paramref name="change"/>'s file holds, so code that loads or runs
    /// what may be any file of its projects, by a value the graph does not read (<see cref="CodebaseAffectedIndex.WideAt"/>),
    /// may load or run it - as <see cref="MetBy"/> finds it read and goes on; a file it holds otherwise, or not at all, is its
    /// own doubt.
    /// </summary>
    private static bool Reads(CodebaseGraphQueries queries, GraphAffecting change)
        => queries.Files.TryGetValue(change.Path, out var entry)
            && entry.State is CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Listed
            && !queries.IsUnheld(change.Path)
            && queries.ExtractOf(change.Path) is not null;

    /// <summary>
    /// The doubt of <paramref name="wide"/>: code of its file loads or runs, by a value the graph does not read, what may be
    /// any file of its projects, so a change of one is in doubt for the tests it names (<see cref="WideMark.Projects"/>).
    /// </summary>
    private static GraphAffectedDoubt Doubt(WideMark wide)
        => new(GraphAffectedDoubts.Unlinked, wide.Path, $"line {wide.Mark.Line.ToString(CultureInfo.InvariantCulture)} holds {wide.Mark.Why}, and what that loads or runs may be any file of its projects")
        {
            Projects = wide.Projects,
        };

    /// <summary>
    /// The marks that may load or run any file of their projects (<see cref="CodebaseAffectedIndex.WideAt"/>) a batch of changes
    /// meets, as the view's queries say them: each met once, by the first change below its projects' folders
    /// whose file the view reads (<see cref="Reads"/>), with every such change, by order. The folders of the changes are walked
    /// from each one's own up to one walked before, so each folder once the batch, and the changes below a folder are found by a
    /// search among them sorted by their folders, once a folder - a mark at the tree's root met by all, one list for every mark
    /// there, a mark's list shared where its folders are one. The work is a step for each change, each folder walked, each mark
    /// and each change written in a list.
    /// </summary>
    private sealed class WideMeeting
    {
        private readonly CodebaseGraphQueries _queries;
        private readonly IReadOnlyList<GraphAffecting> _changes;
        private readonly bool[] _reads;
        private readonly (string Folder, int Order)[] _sorted;
        private readonly IReadOnlyList<int> _all;
        private readonly HashSet<string> _walked = new(StringComparer.Ordinal);
        private readonly HashSet<WideMark> _met = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, IReadOnlyList<int>> _below = new(StringComparer.Ordinal);

        public WideMeeting(CodebaseGraphQueries queries, IReadOnlyList<GraphAffecting> changes)
        {
            _queries = queries;
            _changes = changes;
            _reads = [.. Work.Each(changes).Select(change => Reads(queries, change))];
            _sorted = [.. changes.Select((change, order) => (Folder: CodeGraphIds.DirectoryOf(change.Path), Order: order)).Where(one => _reads[one.Order]).OrderBy(one => one.Folder, StringComparer.Ordinal).ThenBy(one => one.Order)];
            _all = [.. _sorted.Select(one => one.Order).Order()];
        }

        /// <summary>The marks the change of order <paramref name="order"/> is the first to meet, its nearest folder's first, each with every change that meets it.</summary>
        public IEnumerable<(GraphAffectedDoubt Doubt, IReadOnlyList<int> Changes)> FirstMetBy(int order)
        {
            if (!_reads[order])
            {
                yield break;
            }

            for (var folder = CodeGraphIds.DirectoryOf(_changes[order].Path); _walked.Add(folder); folder = CodeGraphIds.DirectoryOf(folder))
            {
                foreach (var mark in _queries.Affecting.WideAt(folder))
                {
                    if (_met.Add(mark))
                    {
                        yield return (Doubt(mark), mark.Folders is [var one] ? Below(one) : [.. mark.Folders.SelectMany(Below).Distinct().Order()]);
                    }
                }

                if (folder.Length == 0)
                {
                    yield break;
                }
            }
        }

        /// <summary>The changes whose files the view reads in <paramref name="folder"/> or below it, by order, made once a folder.</summary>
        private IReadOnlyList<int> Below(string folder)
        {
            if (folder.Length == 0)
            {
                return _all;
            }

            if (_below.TryGetValue(folder, out var known))
            {
                return known;
            }

            // Those of the folder itself, then those below it: a folder's own path sorts before its folders' paths, which follow
            // one another - a name that only begins as it does may stand between.
            var inner = $"{folder}/";
            var own = Bisect.First(_sorted.Length, at => string.CompareOrdinal(_sorted[at].Folder, folder) >= 0);
            var ownEnd = Bisect.First(_sorted.Length, at => string.CompareOrdinal(_sorted[at].Folder, folder) > 0);
            var first = Bisect.First(_sorted.Length, at => string.CompareOrdinal(_sorted[at].Folder, inner) >= 0);
            var end = Bisect.First(_sorted.Length, at => string.CompareOrdinal(_sorted[at].Folder, inner) >= 0 && !_sorted[at].Folder.StartsWith(inner, StringComparison.Ordinal));

            return _below[folder] = [.. Work.Each(_sorted[own..ownEnd].Concat(_sorted[first..end])).Select(one => one.Order).Order()];
        }
    }

    /// <summary>
    /// What a change met before a batch of the marks that may load or run any file of their projects
    /// (<see cref="CodebaseAffectedIndex.WideAt"/>), and meets no more, as <see cref="Before"/> keeps it: every such mark above a
    /// file the view after does not read; above one it reads, only a mark the view after holds no mark alike to - of the same
    /// file, at the same folders, of no fewer projects - whose tests the marks above the file then do not add: none of them
    /// names no project, and they do not name each of its projects between them. What is above a folder is told once a folder,
    /// from what is above the folder it is in - each view's marks at a folder gone through once the batch - and what is gone
    /// once for each folder of the changes and whether the view after reads the file. The changed marks the view after does
    /// not cover above a folder are those above the folder it is in, looked at again only where the view after names more
    /// there, and those at the folder: so the work is a step for each folder walked and each mark there, each mark a folder
    /// gives, and each changed mark still kept above a folder where the view after names more, never the changed marks above
    /// a folder for each folder below it; a batch that changed no such mark costs a step a mark, however many changes it holds.
    /// </summary>
    private sealed class WideGone
    {
        /// <summary>What the view after names above the tree's root: nothing.</summary>
        private static readonly (bool Every, ImmutableHashSet<string> Projects) Nothing = (false, ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal));

        private readonly CodebaseGraphQueries _before;
        private readonly CodebaseGraphQueries _after;
        private readonly HashSet<WideMark> _changed;
        private readonly Dictionary<(string Folder, bool Read), IReadOnlyList<GraphAffectedDoubt>> _gone = [];

        /// <summary>Of each folder walked, every mark of the view before above a file of it, its nearest folder's first: those at the folder on those above it.</summary>
        private readonly Dictionary<string, ImmutableStack<WideMark>> _every = new(StringComparer.Ordinal);

        /// <summary>Of each folder walked, the changed marks above a file of it the view after does not cover there (<see cref="Uncovered"/>), its nearest folder's first.</summary>
        private readonly Dictionary<string, ImmutableStack<WideMark>> _uncovered = new(StringComparer.Ordinal);

        /// <summary>Of each folder walked, what the view after names above a file of it: whether a mark there names no project, and each project the others name.</summary>
        private readonly Dictionary<string, (bool Every, ImmutableHashSet<string> Projects)> _still = new(StringComparer.Ordinal);

        public WideGone(CodebaseGraphQueries before, CodebaseGraphQueries after)
        {
            _before = before;
            _after = after;

            var now = after.Affecting.WideMarks().ToLookup(mark => mark.Path, StringComparer.Ordinal);
            _changed = before.Affecting.WideMarks()
                .Where(was => !now[was.Path].Any(still => still.Folders.SequenceEqual(was.Folders, StringComparer.Ordinal) && Covers(Doubt(still), Doubt(was))))
                .ToHashSet<WideMark>(ReferenceEqualityComparer.Instance);
        }

        /// <summary>What <paramref name="change"/> met before the batch of the marks, and meets no more.</summary>
        public IReadOnlyList<GraphAffectedDoubt> Of(GraphAffecting change)
        {
            if (!Reads(_before, change))
            {
                return [];
            }

            var read = Reads(_after, change);

            if (read && _changed.Count == 0)
            {
                return [];
            }

            var key = (Folder: CodeGraphIds.DirectoryOf(change.Path), Read: read);

            if (_gone.TryGetValue(key, out var known))
            {
                return known;
            }

            if (!read)
            {
                return _gone[key] = [.. Work.Each(Told(_every, key.Folder, ImmutableStack<WideMark>.Empty, Every)).Distinct<WideMark>(ReferenceEqualityComparer.Instance).Select(Doubt)];
            }

            // A mark of the view after that names no project there adds every test: no changed one is gone.
            var still = Told(_still, key.Folder, Nothing, Still);

            return _gone[key] = still.Every
                ? []
                : [.. Work.Each(Told(_uncovered, key.Folder, ImmutableStack<WideMark>.Empty, Uncovered)).Distinct<WideMark>(ReferenceEqualityComparer.Instance).Select(Doubt)];
        }

        /// <summary>Every mark of the view before above a file of <paramref name="folder"/>: those there, on <paramref name="above"/>, those above the folder.</summary>
        private ImmutableStack<WideMark> Every(ImmutableStack<WideMark> above, string folder)
            => _before.Affecting.WideAt(folder).Reverse().Aggregate(above, (marks, mark) => marks.Push(mark));

        /// <summary>
        /// The changed marks above a file of <paramref name="folder"/> the marks of the view after above it do not cover
        /// (<see cref="Covered"/>): those there, on <paramref name="above"/> - those of the folder it is in - kept whole where the
        /// view after names no more at the folder than above it, and each looked at again where it names more, for what the
        /// view after names only grows below a folder. What it names above each folder walked is told first (<see cref="Of"/>).
        /// </summary>
        private ImmutableStack<WideMark> Uncovered(ImmutableStack<WideMark> above, string folder)
        {
            var still = _still[folder];
            var kept = folder.Length > 0 && _still[CodeGraphIds.DirectoryOf(folder)].Equals(still)
                ? above
                : Work.Each(above).Where(mark => !Covered(still, mark)).Reverse().Aggregate(ImmutableStack<WideMark>.Empty, (marks, mark) => marks.Push(mark));

            return _before.Affecting.WideAt(folder).Where(mark => _changed.Contains(mark) && !Covered(still, mark)).Reverse().Aggregate(kept, (marks, mark) => marks.Push(mark));
        }

        /// <summary>What the view after names above a file of <paramref name="folder"/>: what its marks there name, with <paramref name="above"/>, what those above the folder name.</summary>
        private (bool Every, ImmutableHashSet<string> Projects) Still((bool Every, ImmutableHashSet<string> Projects) above, string folder)
        {
            var marks = _after.Affecting.WideAt(folder).ToList();
            return marks.Count == 0 ? above : (above.Every || marks.Exists(mark => mark.Projects.Count == 0), above.Projects.Union(marks.SelectMany(mark => mark.Projects)));
        }

        /// <summary>Whether the marks of the view after above a file, naming <paramref name="still"/>'s projects between them, add every test <paramref name="mark"/> adds: it names projects, and they name each.</summary>
        private static bool Covered((bool Every, ImmutableHashSet<string> Projects) still, WideMark mark)
            => mark.Projects.Count > 0 && mark.Projects.All(still.Projects.Contains);

        /// <summary>
        /// What <paramref name="told"/> holds of <paramref name="folder"/>: each folder's told once, by <paramref name="at"/>, from
        /// what the folder it is in holds - <paramref name="none"/> above the tree's root - so each folder is walked once.
        /// </summary>
        private static T Told<T>(Dictionary<string, T> told, string folder, T none, Func<T, string, T> at)
        {
            var walked = new Stack<string>();
            var above = none;

            for (var each = folder; ; each = CodeGraphIds.DirectoryOf(each))
            {
                if (told.TryGetValue(each, out var known))
                {
                    above = known;
                    break;
                }

                walked.Push(each);

                if (each.Length == 0)
                {
                    break;
                }
            }

            while (walked.TryPop(out var each))
            {
                above = told[each] = at(above, each);
            }

            return above;
        }
    }

    // ---- What is said ----

    private IReadOnlyList<GraphAffectedStep> PathTo(string place)
    {
        var (order, steps) = _walk.WayTo(place);
        return Said(StepOf(Changes[order]), steps);
    }

    /// <summary><paramref name="first"/> and each node <paramref name="steps"/> lead to from it, one after another: a place of no node is passed over, and places of one node are one.</summary>
    private List<GraphAffectedStep> Said(GraphAffectedStep first, IReadOnlyList<GraphStep> steps)
    {
        var said = new List<GraphAffectedStep> { first };

        foreach (var step in steps)
        {
            if (Onward(said[^1], step) is { } next)
            {
                said.Add(next);
            }
        }

        return said;
    }

    /// <summary>The node <paramref name="step"/> leads to, as it stands to the one before it; null where it leads to none, or to that one.</summary>
    private GraphAffectedStep? Onward(GraphAffectedStep before, GraphStep step)
        => _places.NodeOf(step.To) is { } id && id != before.Id ? new GraphAffectedStep(id, NameOf(id), CodebaseAffectedPlaces.Said(step, before.Name)) : null;

    private GraphAffectedStep StepOf(GraphAffecting change)
    {
        var id = change.Id ?? CodeGraphIds.FileId(change.Path);
        return StepOf(id, _queries.KindOfNode(id) is null ? "taken out" : "changed");
    }

    private GraphAffectedStep StepOf(string id, string said) => new(id, NameOf(id), said);

    /// <summary>How a doubt was met.</summary>
    /// <param name="Doubt">The doubt.</param>
    /// <param name="Changes">The changes that are it themselves, by order.</param>
    /// <param name="Place">The place the walk met it at, the best; <see langword="null"/> where it met none.</param>
    private sealed record DoubtMet(GraphAffectedDoubt Doubt, IReadOnlyList<int> Changes, string? Place);

    /// <summary>How a path names the node <paramref name="id"/>: a file by its path, a declaration by its qualified name - by its id, where the view does not hold it.</summary>
    private string NameOf(string id) => CodeGraphIds.PathOf(id) ?? (_queries.PartsOf(id) is [var part, ..] ? part.Node.Qualified.Whole() : id);
}

/// <summary>One change whose affected tests are asked (<see cref="CodebaseAffected.Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore}, IReadOnlyList{GraphAffectedDoubt})"/>).</summary>
/// <param name="Path">The file it is in, relative to the tree with forward separators - where it was, for what it takes out.</param>
public sealed record GraphAffecting(string Path)
{
    /// <summary>
    /// The declaration it changes, adds or takes out, by id; <see langword="null"/> where it is the file's: one it adds or
    /// takes out, or lines of it outside every declaration.
    /// </summary>
    public string? Id { get; init; }
}

/// <summary>
/// What changes made together changed was before them, as far as it is so no more (<see cref="CodebaseAffected.Before"/>):
/// kept with the changes, since no later view can say it. Each place is named as a walk names it
/// (<see cref="CodebaseAffectedPlaces"/>), and kept once for all the changes. It names the build of the graph that made
/// it (<see cref="Revision"/>, <see cref="Extractors"/>): one of another build is kept as none (<see cref="OfThisBuild"/>).
/// </summary>
/// <param name="Changes">What each change changed was, once each.</param>
/// <param name="Steps">The steps a place had and has no more, by the place.</param>
/// <param name="Doubts">The doubt there was at a place and is no more, by the place.</param>
public sealed record GraphBefore(IReadOnlyList<GraphWas> Changes, IReadOnlyDictionary<string, IReadOnlyList<GraphStep>> Steps, IReadOnlyDictionary<string, GraphAffectedDoubt> Doubts)
{
    /// <summary>The linker's revision (<see cref="CodeGraphLinker.Revision"/>) the record was made with; 0 where it names none.</summary>
    public int Revision { get; init; }

    /// <summary>Each extractor the record was made with, its language and its version; none where it names none.</summary>
    public IReadOnlyList<string> Extractors { get; init; } = [];

    /// <summary>The extractors of this build, each its language and its version, in order of the languages.</summary>
    internal static IReadOnlyList<string> ThisBuild { get; } = [.. CodeGraphExtractors.OfThisBuild.All.Select(extractor => $"{extractor.Language} {extractor.Version.ToString(CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal)];

    /// <summary>Whether the record was made by this build of the graph: its linker's revision and its extractors.</summary>
    internal bool OfThisBuild() => Revision == CodeGraphLinker.Revision && Extractors.SequenceEqual(ThisBuild);
}

/// <summary>What one change changed was before it.</summary>
/// <param name="Change">The change.</param>
/// <param name="Held">Whether the view before it held what it names: not where it adds that.</param>
/// <param name="Began">The steps the change began with and does no more.</param>
/// <param name="Doubts">The doubts the change was itself, of a kind it is no more.</param>
public sealed record GraphWas(GraphAffecting Change, bool Held, IReadOnlyList<GraphStep> Began, IReadOnlyList<GraphAffectedDoubt> Doubts);

/// <summary>
/// One test a change or a doubt reaches, as one type runs it, with all a runner needs to say which unit of its own listing
/// holds it: what its implementation says a runner lists it by (<paramref name="Listed"/>), and where it is run.
/// </summary>
/// <param name="Id">The test's id.</param>
/// <param name="Listed">What a runner lists it by.</param>
/// <param name="Qualified">Its qualified name: where it is declared, whatever type runs it.</param>
/// <param name="Path">The file that declares it, relative to the tree with forward separators.</param>
/// <param name="Start">The first line of its declaration.</param>
/// <param name="End">The last line of its declaration.</param>
public sealed record GraphAffectedTest(string Id, ExtractTest Listed, string Qualified, string Path, int Start, int End)
{
    /// <summary>The type that runs it, by id - the one that declares it, or one given its members; <see langword="null"/> where no type declares it.</summary>
    public string? RunBy { get; init; }

    /// <summary>The name of the type that runs it, after those of the types around that one, outermost first; none where no type declares it.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];

    /// <summary>The scope the outermost of <see cref="Types"/> is declared in - or the test, where no type declares it - by its qualified name; <see langword="null"/> where it is the repository's own.</summary>
    public string? Scope { get; init; }

    /// <summary>
    /// The files that run it, relative to the tree with forward separators: those that declare the type that runs it; where
    /// no type declares it, the files of the code that calls the function it is made in for its caller
    /// (<see cref="CodebaseAffectedIndex.CalledIn"/>), else its own.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = [];
}

/// <summary>The kinds of doubt (<see cref="GraphAffectedDoubt.Kind"/>).</summary>
public static class GraphAffectedDoubts
{
    /// <summary>Nothing says what reached the changed file or declaration before the change, or neither the view nor the one before it holds it.</summary>
    public const string Unheld = "unheld";

    /// <summary>The graph does not hold what is in the changed file, or links nothing of it.</summary>
    public const string NotRead = "notRead";

    /// <summary>The changed file is code in a language nothing reads, its tests among it.</summary>
    public const string UnreadLanguage = "unreadLanguage";

    /// <summary>Some of the changed file or declaration was not read, and the change may be of that.</summary>
    public const string UnreadCode = "unreadCode";

    /// <summary>Generated code the graph does not link names or reads what a change reaches.</summary>
    public const string Generated = "generated";

    /// <summary>
    /// Something the graph does not link - reflection, a container, a framework - may be what makes or calls what a change
    /// reaches; or code that loads or runs, by a value the graph does not read, what may be any file of its projects may load
    /// or run what a change changed (<see cref="ExtractDynamic.ProjectWide"/>); or a test is made in a function nothing linked
    /// calls, so where it runs is not known.
    /// </summary>
    public const string Unlinked = "unlinked";

    /// <summary>
    /// What changed of the file - of the tree, where it names none - could not be told, so anything of it may have: never
    /// one the graph finds, but one given it of what the view cannot see (<see cref="CodebaseAffected.Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore}, IReadOnlyList{GraphAffectedDoubt})"/>).
    /// </summary>
    public const string Untold = "untold";

    /// <summary>
    /// A program a change reaches is run as a process by tests nothing says which of: a project builds it to run it and
    /// gives no key a path to it is found by that linked code names (<see cref="ExtractRun"/>), or a leg's runner runs
    /// programs whole and nothing says which unit runs it.
    /// </summary>
    public const string Program = "program";

    /// <summary>Every kind of doubt.</summary>
    public static IReadOnlyList<string> All { get; } = [Unheld, NotRead, UnreadLanguage, UnreadCode, Generated, Unlinked, Untold, Program];
}

/// <summary>One place where what a change affects cannot be told.</summary>
/// <param name="Kind">What cannot be told (<see cref="GraphAffectedDoubts"/>).</param>
/// <param name="Path">
/// The file it is in, relative to the tree with forward separators; empty where one given of what could not be told
/// (<see cref="GraphAffectedDoubts.Untold"/>) is of no one file.
/// </param>
/// <param name="Why">Why, as a clause that follows the name of what it is of.</param>
public sealed record GraphAffectedDoubt(string Kind, string Path, string Why)
{
    /// <summary>The declaration it is of, by id; <see langword="null"/> where it is of the file.</summary>
    public string? Id { get; init; }

    /// <summary>The projects whose tests it adds, by id, with those of every project built on them; none where no project says which tests are its.</summary>
    public IReadOnlyList<string> Projects { get; init; } = [];
}

/// <summary>One node on a path from a change.</summary>
/// <param name="Id">The node, by id; a change's own, whether or not the view holds it.</param>
/// <param name="Name">How a path names it: a file's path, a declaration's qualified name.</param>
/// <param name="Said">How it stands to the one before it, as a clause that follows its name - <c>calls Cart.Add</c>; of the first, whether it was changed or taken out, or why it is in doubt.</param>
public sealed record GraphAffectedStep(string Id, string Name, string Said);
