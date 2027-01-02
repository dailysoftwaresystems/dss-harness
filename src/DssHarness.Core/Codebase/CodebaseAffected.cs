using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The tests that changes of a tree affect, as a view of the graph tells them: each test reached from a change, with the
/// changes that reach it and the path that did; the changes that reach none, with what they did reach; and what could not
/// be told of the changes or of the tree, each with why.
/// </summary>
/// <remarks>
/// <para>
/// A test is chosen one way: from what changed to each member whose code holds a reference bound to it, and from those on,
/// to the tests. It is a relation of its own beside a change's impact (<see cref="GraphRelations.Affected"/>), walked by
/// the same one walk (<see cref="CodebaseContextPack.Walk"/>) to its end, with no cap - over places, not nodes
/// (<see cref="CodebaseAffectedPlaces"/>), as what depends on a node depends on what of it is reached. Each place is gone
/// through once, so it is linear in the places reached and their steps, whatever the changes and the cycles.
/// </para>
/// <para>
/// It knows no language and no runner: what a file's implementation marks in its extract (<see cref="ExtractNode"/>)
/// says which declarations are tests and what runs with what, and <see cref="ExtractTest"/> what a runner lists a test by.
/// It picks nothing to run: which unit of a runner's own listing holds a test is that runner's to say.
/// </para>
/// <para>
/// What could not be told chooses no test: a file no compiler could bind, or the graph could not read, is named with why
/// (<see cref="Doubts"/>), and no test is chosen by it, nor by what a value may be or a name may be of. Only where what
/// changed could not be told, of no one file, is every test left to run (<see cref="Unbounded"/>), which is no choice of
/// this. A change from which no test is reached is <see cref="Untested"/>, with what it did reach
/// (<see cref="ReachedBy"/>).
/// </para>
/// <para>
/// A view says what reaches a thing as it is, and not what did before a change took it out, or took out what reached it: an
/// export, an override, an import made for every file. So what each change changed was before it is told with the change
/// (<see cref="Before"/>), and one it is not told of is said.
/// </para>
/// </remarks>
public sealed class CodebaseAffected
{
    private readonly CodebaseGraphQueries _queries;
    private readonly CodebaseAffectedPlaces _places;

    /// <summary>
    /// The walk from each change, past its gates (<see cref="CodebaseAffectedWalk.Gated"/>): each test past a gate only where
    /// it reaches both of its halves (<see cref="CodebaseAffectedPlaces.HalfOf"/>).
    /// </summary>
    private readonly CodebaseAffectedWalk _walk;

    /// <summary>The order of each change.</summary>
    private readonly Dictionary<GraphAffecting, int> _orders = [];

    /// <summary>The place of each test reached.</summary>
    private readonly Dictionary<(string Id, string? RunBy), string> _runs;

    /// <summary>The changes that reach each test, by its place.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<GraphAffecting>>> _changesOf;

    /// <summary><see cref="Known"/>, walked once, where it is asked of.</summary>
    private readonly Lazy<IReadOnlyList<GraphAffectedTest>> _known;

    /// <summary>The files what changed comes to (<see cref="Files"/>), and the places on the ways there (<see cref="Places"/>), told where they are asked.</summary>
    private readonly Lazy<(IReadOnlyList<GraphAffectedFile> Files, IReadOnlyList<GraphAffectedPlace> Places)> _files;

    /// <summary>The records given that were made by another build of the graph: kept as none, and said of each change they told (<see cref="Unheld"/>).</summary>
    private readonly IReadOnlyList<GraphBefore> _theirs;

    /// <summary>Each file a language's resolver lacked what binds it for, with its whole project (<see cref="CodebaseAffectedIndex.Lacking"/>).</summary>
    private readonly HashSet<string> _lacking;

    /// <summary>The projects that build a changed file of code that could not be read (<see cref="CodebaseAffectedLacks.Unread"/>), by id.</summary>
    private readonly HashSet<string> _notReadIn;

    /// <summary>Each other path of the tree that leads to a changed file, by that file's (<see cref="CodebaseAffectedIndex.PathsTo"/>): no change of its own, what comes to it is the file's.</summary>
    private readonly Dictionary<string, List<string>> _ledTo;

    /// <summary>
    /// Of each link or submodule the change moved or took away (<see cref="GraphAffectedDoubt.Below"/>), the files that build by what is below it, wherever they stand (<see cref="BuildingBelow"/>): what is built by such a file is built
    /// anew, as where that file changed.
    /// </summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _buildingBelow;

    private CodebaseAffected(CodebaseGraphQueries queries, IReadOnlyList<GraphAffecting> changes, IReadOnlyList<GraphBefore> before, IReadOnlyList<GraphAffectedDoubt> untold)
    {
        // A change of a file comes to what each path of the tree that leads to it does too: a build that reads it through a link reads what changed.
        var paths = changes.Select(change => change.Path).ToHashSet(StringComparer.Ordinal);
        _ledTo = Work.Each(changes).Where(change => !change.Rebound).Select(change => change.Path).Distinct(StringComparer.Ordinal)
            .Select(path => (Path: path, Led: queries.Affecting.PathsTo(path).Where(paths.Add).ToList())).Where(of => of.Led.Count > 0).ToDictionary(of => of.Path, of => of.Led, StringComparer.Ordinal);

        _queries = queries;
        Changes = changes;
        _buildingBelow = BuildingBelow(queries, [.. untold.Where(doubt => doubt.Below).Select(doubt => doubt.Path).Distinct(StringComparer.Ordinal)]);

        _lacking = (changes.Count == 0 ? [] : queries.Affecting.Lacking).SelectMany(lack => lack.Files).ToHashSet(StringComparer.Ordinal);

        // A record of another build is kept as none: its places may name what this build never made.
        _theirs = [.. before.Where(one => !one.OfThisBuild())];
        var unread = changes.Count == 0 ? [] : CodebaseAffectedLacks.Unread(queries, queries.Affecting, changes, [.. _ledTo.Values.SelectMany(led => led)], untold);
        _notReadIn = unread.SelectMany(lack => lack.Files).SelectMany(queries.Affecting.BuildersOf).ToHashSet(StringComparer.Ordinal);
        _places = new CodebaseAffectedPlaces(queries, [.. before.Where(one => one.OfThisBuild())], unread);
        IReadOnlyList<IReadOnlyList<GraphStep>> begins = [.. changes.Select(change => (IReadOnlyList<GraphStep>)[.. Beginnings(change).SelectMany(at => _places.Began(at).Concat(_places.BeganLacked(at)).Concat(_places.BeganFailed(at)))])];
        var began = new CodebaseAffectedWalk(_places, begins);
        _walk = began.Gated(IsListed);

        if (LoadedAlone(_walk).Count(path => _places.RunFor(path, IsListed)) > 0)
        {
            began = new CodebaseAffectedWalk(_places, begins);
            _walk = began.Gated(IsListed);
        }

        _files = new(() => Unbounded!.Count > 0 ? ([], []) : FilesOf(began.Gated(place => IsListed(place) || EndOf(place) is not null)));

        for (var order = 0; order < changes.Count; order++)
        {
            _orders.TryAdd(changes[order], order);
        }

        // What could not be told of each change, then of what changed besides, then the files whose references are not known.
        // What was lacking is said first of them all: what of it leaves a leg whole, and what every test of a project.
        var lacked = changes.Count > 0 && _places.Lacked.Lacking.Count > 0;
        Lacking = lacked ? LackingOf(began) : [];
        Unstated = lacked ? UnstatedOf() : [];
        Doubts = [.. Unstated.Select(UnstatedDoubt).Concat(Lacking.Select(LackingDoubt)).Concat(changes.SelectMany(change => Unheld(change).Concat(MetBy(queries, change, _lacking.Contains(change.Path))))).Concat(_ledTo.SelectMany(of => of.Value.Select(led => LedDoubt(led, of.Key)))).Concat(TakenOut(changes)).Concat(untold).Concat(changes.Count == 0 ? [] : Unreferenced().Concat(UnboundNames()).Concat(ByShape())).DistinctBy(doubt => (doubt.Kind, doubt.Path, doubt.Id))];
        Unbounded = [.. Doubts.Where(doubt => doubt.Path.Length == 0)];

        var reached = _walk.Reached.Where(IsListed).ToList();
        var tests = reached.ToHashSet(StringComparer.Ordinal);

        _runs = reached.ToDictionary(place => _places.RunOf(OfPlace(place)), place => place);
        Tests = [.. reached.Select(TestAt)];

        var reaching = _walk.Reaching(tests);

        // What of a file bound to nothing with its whole project names otherwise what it names, its own text unmoved, is no change to test.
        // Nor is one said to reach no test for which a leg runs whole.
        var whole = Unstated.SelectMany(unstated => unstated.Files).ToHashSet(StringComparer.Ordinal);
        Untested = Unbounded.Count > 0 ? [] : [.. changes.Where((change, order) => !reaching.Contains(order) && !AlongLinks(change).Any(at => whole.Contains(at.Path)) && !(change.Rebound && _lacking.Contains(change.Path)))];
        _changesOf = new(() => _walk.SourcesOf(tests, Changes));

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

    /// <summary>
    /// What could not be told, each once with why, and none of it choosing a test but a file its language's tool failed on (<see cref="ExtractDynamic.ToolFailed"/>): of the changes themselves first, then of
    /// what changed besides, then each file of the view whose references are not known - one no compiler could bind, one
    /// whose read does not read back.
    /// </summary>
    public IReadOnlyList<GraphAffectedDoubt> Doubts { get; }

    /// <summary>
    /// What a language's resolver lacked to bind a project the changes come to - a file of it changed, or one of a project it is
    /// built on, at any remove, as the project files say - each once with every project taken whole for it: which of its tests a
    /// change reaches is not known, so every one is in <see cref="Tests"/>, with every test of each project built on it, or that may be.
    /// So too of a changed file of code that could not be read, whatever stopped it (<see cref="CodebaseAffectedLacks.Unread"/>).
    /// None of a project no change comes to, whose tests none runs for. So too of one bound to nothing as it was before the
    /// changes and bound now (<see cref="GraphBefore.Lacking"/>): what they came to then, nothing says.
    /// </summary>
    public IReadOnlyList<GraphLackingReached> Lacking { get; }

    /// <summary>
    /// What a language's resolver lacked where no project the graph reads builds a changed file of the language: nothing says what is
    /// built on it, so the legs that may run what is run whole, which the configuration says
    /// (<see cref="Testing.Affected.AffectedRunners.OnLeg"/>).
    /// </summary>
    public IReadOnlyList<GraphUnstated> Unstated { get; }

    /// <summary>
    /// Each other test the view holds - one no change reaches - once for each type that runs it: with <see cref="Tests"/>,
    /// every test the graph knows, so a test a run reports is found in the file that declares it. A test made in a function
    /// nothing linked calls is none of them: the file it runs in is not known.
    /// </summary>
    public IReadOnlyList<GraphAffectedTest> Known => _known.Value;

    /// <summary>
    /// Each file the view read in which what changed comes to its end, once: one where a program begins that runs what
    /// changed, or whose load does (<see cref="GraphAffectedFile.Begins"/>), else one that declares a function what changed
    /// comes to and nothing of the view calls - which only code the view does not hold may, as the main a build generates
    /// does. What runs such a file's program is no test the graph knows: a build says what program the file is a source of,
    /// and a runner whether it runs that. None where every test is left to run (<see cref="Unbounded"/>). Told where it is
    /// asked, by one more walk of the same places, so it is linear in what the changes reach, as the tests are.
    /// </summary>
    public IReadOnlyList<GraphAffectedFile> Files => _files.Value.Files;

    /// <summary>
    /// Each place on a way from a change to an end of <see cref="Files"/>, with the files it stands in and each step to it: what
    /// a build, which alone says of which files a program is made, is held to - a program runs what changed by a way through its
    /// own files, never by one through another program's function of the same name. Linear in what the changes reach.
    /// </summary>
    public IReadOnlyList<GraphAffectedPlace> Places => _files.Value.Places;

    /// <summary>
    /// Each file of the view in which a program begins (<see cref="ExtractNode.Entry"/>), in order: what tells a program that
    /// begins in a file of the tree from one whose beginning the view does not hold. A step for each declaration.
    /// </summary>
    public IReadOnlyList<string> Programs => [.. _queries.Answering(GraphFileAnswers.Entries).Where(path => !_queries.IsKeptOut(path))];

    /// <summary>
    /// Those of <see cref="Doubts"/> of no one file: what changed could not be told at all, so where there is one, every test
    /// is left to run.
    /// </summary>
    public IReadOnlyList<GraphAffectedDoubt> Unbounded { get; }

    /// <summary>Each change that reaches no test, whatever else is said of it; none where every test is left to run (<see cref="Unbounded"/>).</summary>
    public IReadOnlyList<GraphAffecting> Untested { get; }

    /// <summary>The tests <paramref name="changes"/> affect, as <paramref name="queries"/>' view - the tree with every one of them made - says them.</summary>
    /// <param name="queries">The view.</param>
    /// <param name="changes">The changes; none is no change.</param>
    /// <param name="before">
    /// What they changed was before (<see cref="Before"/>): one for all of them, or one for each time some were made. Each
    /// change is one of these, what it adds among them, or is said as not told. One made by another build of the graph
    /// (<see cref="GraphBefore.OfThisBuild"/>) is kept as none: each change it told is `unheld`, saying which build told
    /// it.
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
    /// What changed that could not be told, so the view cannot see (<see cref="GraphAffectedDoubts.Untold"/>): of the file it
    /// names, or of the tree where it names none (an empty path), which leaves every test to run (<see cref="Unbounded"/>).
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
    /// it, and from a set of files it was in, that <paramref name="before"/> says and <paramref name="after"/> does not.
    /// It is kept with the changes, since no later view can say it, and is small where they changed
    /// little of that: what still holds is each later view's to say.
    /// </summary>
    /// <remarks>
    /// Each declaration a change names is asked of with all it declares, and each file one names with all its declarations,
    /// for a type's own lines and a file's decide what reaches those; each once, however many changes it is of. A declaration only a toolchain
    /// makes (<see cref="CodeGraphGeneratedMember"/>) is told with what came to it, up to the code written.
    /// </remarks>
    /// <param name="before">The view of the tree without the changes.</param>
    /// <param name="after">The view of the tree with them.</param>
    /// <param name="changes">The changes: of what they changed, of what they took out, and of what they added.</param>
    public static GraphBefore Before(CodebaseGraphQueries before, CodebaseGraphQueries after, IReadOnlyList<GraphAffecting> changes)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(changes);

        var (then, now) = (new CodebaseAffectedPlaces(before, [], []), new CodebaseAffectedPlaces(after, [], []));
        var steps = new Dictionary<string, IReadOnlyList<GraphStep>>(StringComparer.Ordinal);

        // What reads a set of files is told by the set, which none of them may be in any more, nor any file at all; and what comes to a declaration only a
        // toolchain makes, by that one, for the changes may have it made otherwise, or what came to it come to another: it stands no more then, or for others alone.
        var places = Walk.Visit(
            before.Affecting.ChangedBy(changes).SelectMany(then.Of),
            place => place,
            place => then.Steps(place).Select(step => step.To).Where(to => before.IsSet(OfPlace(to)) || CodeGraphGeneratedMember.Is(OfPlace(to))),
            comparer: StringComparer.Ordinal);

        foreach (var place in places)
        {
            // Each place as the view with the changes names it: a function a second file defines now is its own file's there.
            var at = now.Named(place, then);
            var known = after.KindOfNode(CodebaseAffectedPlaces.IdOf(at)) is null ? [] : now.Steps(at).Select(step => step.To).ToHashSet(StringComparer.Ordinal);
            var gone = then.Steps(place).Where(step => !IsRun(step.To) && !IsMade(step.To) && !IsWay(step.To)).Select(Now).Where(step => !known.Contains(step.To)).ToList();

            if (gone.Count > 0)
            {
                steps[at] = steps.TryGetValue(at, out var others) ? [.. others.Concat(gone).Distinct()] : gone;
            }
        }

        var silenced = CodebaseAffectedSilenced.Of(before, after, changes);
        var reading = CodebaseAffectedLoaded.Of(before, after, changes);

        return new GraphBefore([.. changes.Distinct().Select(Was)], steps) { Revision = CodeGraphLinker.Revision, Extractors = GraphBefore.ThisBuild, Lacking = Lacking() };

        // What was lacking before, whether or not it is now: what the changes came to through it no later view can say, which may bind it again.
        IReadOnlyList<GraphLacking>? Lacking()
            => before.Affecting.Lacks.OfASide() is { Count: > 0 } lacking ? lacking : null;

        GraphStep Now(GraphStep step) => now.Named(step.To, then) is var named && named == step.To ? step : step with { To = named };

        GraphWas Was(GraphAffecting change)
        {
            var begins = now.Began(change).Select(step => step.To).ToHashSet(StringComparer.Ordinal);

            return new GraphWas(change, IsHeld(before, change), [.. then.Began(change).Select(Now).Where(step => !begins.Contains(step.To)), .. (silenced.GetValueOrDefault(change) ?? []).Select(CodebaseAffectedPlaces.OfSilenced), .. (reading.GetValueOrDefault(change) ?? []).Select(CodebaseAffectedPlaces.OfReading)]);
        }
    }

    /// <summary>The changes that reach <paramref name="test"/>, one list for every test the same ones reach.</summary>
    /// <param name="test">One of <see cref="Tests"/>.</param>
    public IReadOnlyList<GraphAffecting> ChangesOf(GraphAffectedTest test) => _changesOf.Value.GetValueOrDefault(PlaceOf(test), []);

    /// <summary>The best path to <paramref name="test"/>, from a change that reaches it: each node on it once, with how it stands to the one before.</summary>
    /// <param name="test">One of <see cref="Tests"/>.</param>
    public IReadOnlyList<GraphAffectedStep> PathOf(GraphAffectedTest test)
    {
        return WayTo(_walk, PlaceOf(test));
    }

    /// <summary>The best path <paramref name="walk"/> came to <paramref name="place"/> by, from the change it begins at.</summary>
    private IReadOnlyList<GraphAffectedStep> WayTo(CodebaseAffectedWalk walk, string place)
    {
        var (order, steps) = walk.WayTo(place);
        return Said(StepOf(Changes[order]), steps);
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

        // Two definitions of one name are one node and two steps, each named with its file.
        var first = StepOf(change);
        var seen = new HashSet<(string Id, string Name)> { (first.Id, first.Name) };
        var reached = new List<GraphAffectedStep>();

        // What each place is named by where it is a node's, and what the one it is reached from is where it is none's.
        var named = new Dictionary<string, GraphAffectedStep>(StringComparer.Ordinal);

        foreach (var (from, step) in _walk.From(order))
        {
            var before = named.GetValueOrDefault(from, first);
            named[step.To] = Onward(before, from, step) ?? before;

            if (seen.Add((named[step.To].Id, named[step.To].Name)))
            {
                reached.Add(named[step.To]);
            }
        }

        return reached;
    }

    /// <summary>Whether <paramref name="queries"/>' view holds what <paramref name="change"/> names: its declaration, or its file where it names none.</summary>
    private static bool IsHeld(CodebaseGraphQueries queries, GraphAffecting change)
        => change.Id is { } id ? queries.KindOfNode(id) is not null : queries.Files.ContainsKey(change.Path);

    /// <summary>The files something of which that runs as they are loaded <paramref name="walk"/> comes to, and to no test that runs in them (<see cref="CodebaseAffectedPlaces.Load"/>).</summary>
    private List<string> LoadedAlone(CodebaseAffectedWalk walk)
    {
        var loaded = walk.Reached.Select(CodebaseAffectedPlaces.Parsed).Where(place => place.As == CodebaseAffectedPlaces.Load).Select(place => CodeGraphIds.PathOf(place.Of)).OfType<string>().ToList();

        if (loaded.Count == 0)
        {
            return loaded;
        }

        var run = walk.Reached.Where(IsListed).Select(TestAt).SelectMany(test => test.Files.Append(test.Path)).ToHashSet(StringComparer.Ordinal);
        return [.. loaded.Where(path => !run.Contains(path))];
    }

    private static bool IsRun(string place) => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Run;

    /// <summary>
    /// Whether <paramref name="place"/> is what a function makes for its callers, the tests it makes among them: what calls
    /// it no more runs none of them, and those it makes for another caller run there as they did.
    /// </summary>
    private static bool IsMade(string place) => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Made;

    /// <summary>
    /// Whether <paramref name="place"/> is a way a name comes to have a say in a variable of its file by, which another reading of the file
    /// gives another number: what one gone leads to is told by the value the variable is given (<see cref="CodebaseAffectedLoaded"/>), and, where the
    /// file writes the name as it did, by what that binds to now (<see cref="GraphAffecting.Names"/>).
    /// </summary>
    private static bool IsWay(string place) => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Way;

    /// <summary>
    /// Whether <paramref name="place"/> is of a test a runner's unit may be told to hold: not one made in a function nothing
    /// linked calls, whose file it runs in is not known (<see cref="CodebaseAffectedIndex.CalledIn"/>).
    /// </summary>
    private bool IsListed(string place) => IsRun(place) && !(_places.RunOf(OfPlace(place)) is (var test, null) && _queries.Affecting.CalledIn(test) is []);

    private static string OfPlace(string place) => CodebaseAffectedPlaces.Parsed(place).Of;

    private string PlaceOf(GraphAffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return _runs.TryGetValue((test.Id, test.RunBy), out var place) ? place : throw new ArgumentOutOfRangeException(nameof(test), test, "Not a test the changes reach.");
    }

    // ---- The files a program may be made of ----

    /// <summary>
    /// The files whose program runs what is at <paramref name="place"/>, where what changed comes to its end there, and
    /// whether it runs whatever calls it: a file as what loading it does (<see cref="CodebaseAffectedPlaces.Loaded"/>), a
    /// member a program begins at, and one run with its whole program (<see cref="ExtractNode.WithProject"/>), which is said to
    /// run as what holds it is loaded; else a function nothing calls. <see langword="null"/> for any other place: what is there runs where what names it does, and
    /// a value nothing names is run by nothing.
    /// </summary>
    private (IEnumerable<string> Paths, bool Begins, bool Loads)? EndOf(string place)
    {
        var (@as, of) = CodebaseAffectedPlaces.Parsed(place);

        if (@as == CodebaseAffectedPlaces.Loaded)
        {
            return CodeGraphIds.PathOf(of) is { } loaded ? ([loaded], true, false) : null;
        }

        if (@as is not (CodebaseAffectedPlaces.Declaration or CodebaseAffectedPlaces.Defined or CodebaseAffectedPlaces.Own))
        {
            return null;
        }

        // What only says that a function is somewhere runs nothing: its definition does - one of several files', its own file's.
        var (id, file) = CodebaseAffectedPlaces.DefinitionAt(place);
        var parts = (file is null ? _queries.PartsOf(id) : _queries.PartIn(id, file) is { } its ? [its] : []).Where(part => part.Node is { Kind: CodeNodeKinds.Member, Prototype: false }).ToList();
        var begins = parts.Exists(part => part.Node.Entry || part.Node.WithProject);

        return begins || (parts.Exists(part => part.Node.MinArity is not null) && _places.Steps(place).Count == 0)
            ? (parts.Select(part => part.Path), begins, parts.Exists(part => part.Node.WithProject && !part.Node.Entry))
            : null;
    }

    /// <summary>
    /// The files <paramref name="walk"/> comes to an end in (<see cref="EndOf"/>), each once, best first: by the best way to where
    /// its program begins, where it comes to one, else to a function nothing calls; with each place on a way to one
    /// (<see cref="PlacesTo"/>).
    /// </summary>
    private (IReadOnlyList<GraphAffectedFile> Files, IReadOnlyList<GraphAffectedPlace> Places) FilesOf(CodebaseAffectedWalk walk)
    {
        var ends = new Dictionary<string, (string Place, bool Begins)>(StringComparer.Ordinal);
        var endsIn = new Dictionary<string, List<(string Place, bool Begins, bool Loads)>>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (var place in walk.Reached)
        {
            Work.Step();

            if (EndOf(place) is not var (paths, begins, loads))
            {
                continue;
            }

            foreach (var path in paths)
            {
                Work.Step();

                if (_queries.Files.GetValueOrDefault(path)?.State != CodeFileStates.Parsed)
                {
                    continue;
                }

                if (!ends.TryGetValue(path, out var known))
                {
                    order.Add(path);
                    endsIn[path] = [];
                }

                endsIn[path].Add((place, begins, loads));

                if (known.Place is null || (begins && !known.Begins))
                {
                    ends[path] = (place, begins);
                }
            }
        }

        var changesOf = walk.SourcesOf(ends.Values.Select(end => end.Place).ToHashSet(StringComparer.Ordinal), Changes);

        var (places, placeAt) = PlacesTo(walk, [.. endsIn.Values.SelectMany(own => own).Select(end => end.Place).Distinct(StringComparer.Ordinal)]);

        return (
            [
                .. order.Select(path => new GraphAffectedFile(path, ends[path].Begins, changesOf[ends[path].Place], WayTo(walk, ends[path].Place))
                {
                    Ends = [.. endsIn[path].Select(end => new GraphAffectedEnd(placeAt[end.Place], end.Begins) { Loads = end.Loads })],
                }),
            ],
            places);
    }

    /// <summary>
    /// Each place <paramref name="walk"/> reaches from which one of <paramref name="ends"/> is reached, with each step to it from
    /// another of them or from a change, and where each is in the list. A step for each step of the places reached.
    /// </summary>
    private (IReadOnlyList<GraphAffectedPlace> Places, IReadOnlyDictionary<string, int> At) PlacesTo(CodebaseAffectedWalk walk, IReadOnlyList<string> ends)
    {
        // What a step is said to come from is what the way that takes it names last: more than one way may take it.
        var before = new GraphAffectedStep(string.Empty, GraphAffectedLink.Before, string.Empty);
        var into = new Dictionary<string, List<(string From, GraphStep Step)>>(StringComparer.Ordinal);
        var began = new Dictionary<string, List<(int Change, GraphStep Step)>>(StringComparer.Ordinal);

        for (var change = 0; change < Changes.Count; change++)
        {
            foreach (var step in Beginnings(Changes[change]).SelectMany(_places.Began))
            {
                Work.Step();
                Into(began, step.To).Add((change, step));
            }
        }

        foreach (var place in walk.Reached)
        {
            Work.Step();

            foreach (var step in walk.Steps(place))
            {
                Work.Step();
                Into(into, step.To).Add((place, step));
            }
        }

        // From the ends back: only what leads to one is kept.
        var kept = Walk.Visit(ends, place => place, place => into.GetValueOrDefault(place, []).Select(step => step.From), comparer: StringComparer.Ordinal).ToList();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var place in kept)
        {
            at[place] = at.Count;
        }

        return ([.. kept.Select(place => new GraphAffectedPlace(FilesAt(place), [.. FromChanges(place), .. FromPlaces(place)]) { Defined = _places.DefinedAt(place) })], at);

        IEnumerable<GraphAffectedLink> FromChanges(string place)
            => began.GetValueOrDefault(place, []).Select(first => new GraphAffectedLink(null, first.Change, Said(StepOf(Changes[first.Change]), [first.Step])));

        IEnumerable<GraphAffectedLink> FromPlaces(string place)
            => into.GetValueOrDefault(place, []).Select(step => new GraphAffectedLink(at[step.From], null, Onward(before, step.From, step.Step) is { } next ? [next] : []));

        static List<TItem> Into<TItem>(Dictionary<string, List<TItem>> of, string place)
        {
            if (!of.TryGetValue(place, out var held))
            {
                of[place] = held = [];
            }

            return held;
        }
    }

    /// <summary>The files what is at <paramref name="place"/> stands in, each a definition's and none that only says it is somewhere: none for a place of no one file, which any program may meet.</summary>
    private IReadOnlyList<string> FilesAt(string place)
        => _places.NodeOf(place) is not { } id ? []
            : CodebaseAffectedPlaces.DefinitionAt(place).Path is { } definition ? [definition]
            : CodeGraphIds.PathOf(id) is { } path ? [path]
            : [.. _queries.PartsOf(id).Where(part => !part.Node.Prototype).Select(part => part.Path).Distinct(StringComparer.Ordinal)];

    // ---- The tests ----

    /// <summary>The files that declare the type <paramref name="type"/>, in order.</summary>
    private List<string> FilesOf(string type) => [.. _queries.PartsOf(type).Select(part => part.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The type <paramref name="type"/> and each it is declared in, innermost first; none where it is no type of the view's files.</summary>
    private List<ExtractNode> TypesAround(string? type)
    {
        var around = new List<ExtractNode>();

        for (var at = type; at is not null && _queries.KindOfNode(at) == CodeNodeKinds.Type; at = _queries.Affecting.Holder(around[^1]))
        {
            around.Add(_queries.PartsOf(at)[0].Node);
        }

        return around;
    }

    /// <summary>The test at <paramref name="place"/>, with what says which unit of a runner's listing holds it.</summary>
    private GraphAffectedTest TestAt(string place)
    {
        var (id, type) = _places.RunOf(OfPlace(place));
        var (path, node) = _queries.PartsOf(id).First(part => part.Node.Listed is not null);
        var around = TypesAround(type);

        // One only generated code declares is in no file: its own project's file says it, and what a runner lists it by.
        var made = type is null ? null : _queries.GeneratedType(type);
        IReadOnlyList<string> files = made is { } own ? [own.Path]
            : type is not null ? FilesOf(type)
            : _queries.Affecting.CalledIn(id) is { Count: > 0 } calling ? calling
            : [path];

        return new GraphAffectedTest(id, node.Listed!, node.Qualified.Whole(), path, node.Start, node.End)
        {
            RunBy = type,
            Types = made?.Type.Names ?? [.. around.Select(one => one.Name).Reverse()],
            Scope = made is { } held ? held.Type.Scope : (around.Count > 0 ? around[^1] : node).Scope?.Whole(),
            Files = files,
            BuiltUntold = made is null && files.All(_queries.Affecting.IsBuiltUntold),
        };
    }

    // ---- What could not be told ----

    /// <summary>Why a file the view holds as read is named where it holds no extract of it that reads (<see cref="CodebaseGraphQueries.Unheld"/>): the one sentence of it, whether a change is of the file or not.</summary>
    internal const string NotReadBack = "the graph holds it as read, and what was read does not read back, so no test is chosen by what only that says";

    /// <summary>
    /// Why a file the view holds as given to no implementation one it uses claims is named where it did not change
    /// (<see cref="CodebaseGraphQueries.Untold"/>): what the graph could not read of it (<see cref="CouldNotRead"/>).
    /// </summary>
    /// <param name="entry">The file's entry.</param>
    internal static string UnreadWhy(CodeGraphFileEntry entry) => $"{CouldNotRead(entry)}, so no test is chosen by what it names";

    /// <summary>
    /// What the graph could not read of a file in a state it declares nothing in: its why where its entry says one, else its
    /// state - what a doubt of it says, and what is untold of the settings it may give (<see cref="CodeGraphSettings.Untold"/>).
    /// </summary>
    /// <param name="entry">The file's entry.</param>
    internal static string CouldNotRead(CodeGraphFileEntry entry) => entry.Why is { } why ? $"the graph could not read it: {why}" : $"the graph holds it {entry.State}";

    /// <summary>
    /// Each file of the view whose references are not known, once: one it holds as read and holds no extract of that reads, where the answer
    /// was to read it (<see cref="CodebaseGraphQueries.Unheld"/>) - never one the view's lookups say everything asked of -, one it holds as given to no implementation where one it uses claims it
    /// (<see cref="CodebaseGraphQueries.Untold"/>), and one its resolver bound to nothing
    /// (<see cref="CodeGraphResolverMarks.Unbound"/>), with why - but one its whole project is bound to nothing with
    /// (<see cref="Lacking"/>), said once of them all where a change comes to it, and not where none does. What only such a file's extract says is said by none, so no test
    /// is chosen by it.
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> Unreferenced()
    {
        // Asked first, for it reads what it answers from: a view knows an extract that does not read once it was asked for.
        var unbound = _queries.Affecting.Unbound;

        return Work.Each(_queries.Unheld).Select(path => new GraphAffectedDoubt(GraphAffectedDoubts.NotRead, path, NotReadBack))
            .Concat(Work.Each(_queries.Untold).Select(path => new GraphAffectedDoubt(GraphAffectedDoubts.NotRead, path, UnreadWhy(_queries.Files[path]))))
            .Concat(Work.Each(unbound).Where(file => !_lacking.Contains(file.Path)).Select(file => UnboundDoubt(file.Path, file.Mark)));
    }

    /// <summary>
    /// The doubt of each changed file that declares what a place of its language, or of one that shares names with it, may be of: one that
    /// writes the name of a declaration changed there and is bound to nothing. Said once a file, with how many there are; nothing is said of
    /// a place that writes no name of what changed.
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> UnboundNames()
    {
        foreach (var file in Work.Each(Changes).Where(change => change.Id is not null && !change.Rebound).GroupBy(change => change.Path, StringComparer.Ordinal))
        {
            if (!_queries.Files.TryGetValue(file.Key, out var entry) || entry.Language is not { } language)
            {
                continue;
            }

            var naming = CodeGraphExtractors.OfThisBuild.Naming(language);
            var named = file.SelectMany(change => _queries.PartsOf(change.Id!)).Select(part => part.Node.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Select(name => (Name: name, Files: _queries.Affecting.UnboundNames[name].Where(at => _queries.Files[at.Path].Language is { } of && naming.Contains(of)).ToList()))
                .Where(name => name.Files.Count > 0).ToList();

            if (named.Count > 0)
            {
                var files = named.SelectMany(name => name.Files.Select(at => at.Path)).Distinct(StringComparer.Ordinal).Count();

                yield return new(
                    GraphAffectedDoubts.UnboundName,
                    file.Key,
                    $"{ReportText.Listed([.. named.Select(name => $"'{name.Name}'")], "and")} changed in it, and {ReportText.Counted(named.Sum(name => name.Files.Sum(at => at.Places)), "place")} in {ReportText.Counted(files, "file")} that nothing binds may mean {(named.Count == 1 ? "it" : "them")} by that name, so a test that reaches the change through those alone is not chosen");
            }
        }
    }

    /// <summary>
    /// The doubt of each file that declares a member changed, or come to from a change, which a type met by its shape has too
    /// (<see cref="CodebaseAffectedIndex.ShapesOf"/>): no compiler says whether its class stands in that type's place anywhere, so the walk
    /// ends there. Said once a file, of its first such member, with every one of them; linear in what the changes reach.
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> ByShape()
    {
        if (!_queries.Affecting.HasShapes)
        {
            return [];
        }

        var changed = Changes.Where(change => change.Id is not null && !change.Rebound).Select(change => (change.Path, Id: change.Id!)).Distinct().ToList();
        var own = changed.Select(change => change.Id).ToHashSet(StringComparer.Ordinal);

        return Work.Each(changed.Select(change => (change.Path, change.Id, Changed: true))
                .Concat(_walk.Reached.Select(_places.NodeOf).OfType<string>().Distinct(StringComparer.Ordinal).Where(id => !own.Contains(id))
                    .Select(id => (Path: _queries.PartsOf(id).Select(part => part.Path).FirstOrDefault() ?? string.Empty, Id: id, Changed: false))))
            .Select(member => (member.Path, member.Id, member.Changed, Shapes: _queries.Affecting.ShapesOf(member.Id)))
            .Where(member => member.Shapes is not null)
            .GroupBy(member => member.Path, StringComparer.Ordinal)
            .Select(file =>
            {
                string[] said = [.. new[] { (Changed: true, Words: "changed in it"), (Changed: false, Words: "in it comes to what changed") }
                    .Select(kind => (Named: file.Where(member => member.Changed == kind.Changed).Select(member => $"'{NameOf(member.Id)}'").Distinct(StringComparer.Ordinal).ToList(), kind.Words))
                    .Where(kind => kind.Named.Count > 0)
                    .Select(kind => $"{ReportText.Listed(kind.Named, "and")} {(kind.Named.Count > 1 ? kind.Words.Replace("comes", "come", StringComparison.Ordinal) : kind.Words)}")];

                return new GraphAffectedDoubt(
                    GraphAffectedDoubts.UnboundName,
                    file.Key,
                    $"{string.Join(", ", said)}, and may be reached through {ReportText.Listed([.. file.Select(member => CodebaseAffectedIndex.ShapeSaid(NameOf(member.Shapes!.Value.First), member.Shapes!.Value.Count)).Distinct(StringComparer.Ordinal)], "and")}, for a class stands in for a type that has its members without naming it, so a test that reaches the change through that alone is not chosen")
                {
                    Id = file.First().Id,
                };
            });
    }

    /// <summary>The declaration <paramref name="id"/> names, by its qualified name.</summary>
    private string NameOf(string id) => _queries.PartsOf(id).Select(part => part.Node.Qualified.Whole()).FirstOrDefault() ?? id;

    /// <summary>
    /// Each lack a changed file of whose language no project the graph reads builds, so nothing says what is built on it
    /// (<see cref="CodebaseAffectedLacks.UnstatedOf"/>), with those files.
    /// </summary>
    private List<GraphUnstated> UnstatedOf()
        => [.. Work.Each(Changes)
            .Where(change => !change.Rebound)
            .SelectMany(AlongLinks)
            .Select(change => (change.Path, Lack: _places.Lacked.UnstatedOf(change.Path)))
            .Where(change => change.Lack is not null)
            .GroupBy(change => change.Lack!.Value, change => change.Path)
            .OrderBy(lack => lack.Key)
            .Select(lack => new GraphUnstated(_places.Lacked.Lacking[lack.Key].Lack, [.. lack.Distinct(StringComparer.Ordinal)], [.. _places.Lacked.Projects[lack.Key].Unstated.Order(StringComparer.Ordinal)]))];

    /// <summary>What says that nothing says what is built on the files of <paramref name="unstated"/>, at the first of them.</summary>
    private static GraphAffectedDoubt UnstatedDoubt(GraphUnstated unstated)
        => new(GraphAffectedDoubts.Lacking, unstated.Files[0], $"{unstated.Lack.Of} is bound to nothing here, it changed, and no project file the graph reads says what is built on it, and nothing here tells what uses it: every test runs of a leg that builds {ReportText.Listed(unstated.Languages, "or")}, or whose project's folder holds it, and of no other: {unstated.Lack.Why}");

    /// <summary>What says of <paramref name="lack"/> which projects are taken whole for it, at the first of them.</summary>
    private static GraphAffectedDoubt LackingDoubt(GraphLackingReached lack)
        => new(GraphAffectedDoubts.Lacking, lack.Projects[0], $"{lack.Lack.Of} is bound to nothing here, so nothing says which tests the changes reach through it, and every test of {Quoted(lack.Projects)} runs"
            + (lack.Unseen.Count == 0 ? string.Empty : $" - {Quoted(lack.Unseen)} as what {(lack.Unseen.Count == 1 ? "it is" : "they are")} built on is not all told by {(lack.Unseen.Count == 1 ? "its" : "their")} project files")
            + $": {lack.Lack.Why}");

    private static string Quoted(IReadOnlyList<string> projects) => ReportText.Listed([.. projects.Select(project => $"'{project}'")], "and");

    /// <summary>
    /// The lacks <paramref name="walk"/> comes to, in order, each project taken whole (<see cref="CodebaseAffectedPlaces.Every"/>)
    /// with one of them: with its own, where one left it bound to nothing itself, else with the first it is built on.
    /// </summary>
    private List<GraphLackingReached> LackingOf(CodebaseAffectedWalk walk)
    {
        var index = _queries.Affecting;
        var places = walk.Reached.Where(place => CodebaseAffectedPlaces.Parsed(place).As == CodebaseAffectedPlaces.Every).ToHashSet(StringComparer.Ordinal);
        var given = new HashSet<string>(StringComparer.Ordinal);
        var own = _places.Lacked.Projects.Select(lack => lack.Projects.Select(Every).Where(place => places.Contains(place) && given.Add(place)).ToList()).ToList();
        var changesOf = walk.SourcesOf(places, Changes);
        var lacks = new List<GraphLackingReached>();

        foreach (var (order, begun) in own.Index().Where(lack => lack.Item.Count > 0))
        {
            var taken = Walk.Visit(
                    begun,
                    place => place,
                    place => _places.Steps(place).Select(step => step.To).Where(to => CodebaseAffectedPlaces.Parsed(to).As is CodebaseAffectedPlaces.Every or CodebaseAffectedPlaces.EveryUnseen).Where(given.Add),
                    comparer: StringComparer.Ordinal)
                .Select(CodebaseAffectedPlaces.Parsed).Where(place => place.As == CodebaseAffectedPlaces.Every).Select(place => place.Of)
                .ToList();
            var files = taken.SelectMany(index.FilesOfProject).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

            var unread = FilesDeclaring(taken.Where(project => _queries.PartsOf(project).Any(part => index.UnreadLanguageOf(part.Path) is not null) || _notReadIn.Contains(project)
                || index.FilesOfProject(project).Any(file => _queries.Files[file].State != CodeFileStates.Generated && index.IsUnread(file) && index.LanguagesOf(file).Count > 0)));

            lacks.Add(new GraphLackingReached(
                _places.Lacked.Lacking[order].Lack,
                FilesDeclaring(taken),
                files,
                [
                    .. Work.Each(files).SelectMany(_queries.InFile).Where(id => _queries.KindOfNode(id) == CodeNodeKinds.Type).Distinct(StringComparer.Ordinal)
                        .Select(id => (Around: TypesAround(id), Files: FilesOf(id))).Select(type => new GraphDeclaredType(type.Around[^1].Scope?.Whole(), [.. type.Around.Select(one => one.Name).Reverse()], type.Files)),
                ],
                FrameworksOf(files, unread),
                [.. taken.SelectMany(project => changesOf[Every(project)]).Distinct()])
            {
                Unread = unread,
                Unseen = FilesDeclaring(taken.Where(project => !_places.Lacked.IsLacked(project) && index.Unseen(CodebaseAffectedIndex.LanguageOf(project)).Contains(project, StringComparer.Ordinal))),
            });
        }

        return lacks;

        IReadOnlyList<string> FilesDeclaring(IEnumerable<string> projects) => [.. projects.Select(project => _queries.PartsOf(project)[0].Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        static string Every(string project) => CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Every, project);
    }

    /// <summary>The frameworks a test in <paramref name="files"/>, or of the project files <paramref name="unread"/>, whose code was not read or nothing reads, may be of (<see cref="CodeTestFrameworks.Of"/>); none where it may be of any.</summary>
    private IReadOnlyList<string> FrameworksOf(IEnumerable<string> files, IEnumerable<string> unread)
    {
        var each = files.SelectMany(_queries.Affecting.ReadersOf).Where(reader => reader.BuiltBy is not null).Select(reader => reader.Language).Distinct(StringComparer.Ordinal)
            .Concat(unread.Select(_queries.Affecting.UnreadLanguageOf).OfType<string>().Distinct(StringComparer.Ordinal))
            .Select(CodeTestFrameworks.Of).ToList();

        return each.Exists(frameworks => frameworks.Count == 0) ? [] : [.. each.SelectMany(frameworks => frameworks).Distinct(StringComparer.Ordinal)];
    }

    /// <summary><paramref name="change"/>, then the change of each other path that leads to its file, which is that one.</summary>
    private IEnumerable<GraphAffecting> AlongLinks(GraphAffecting change)
        => change.Rebound || !_ledTo.TryGetValue(change.Path, out var led) ? [change] : [change, .. led.Select(path => new GraphAffecting(path))];

    /// <summary><paramref name="change"/> and that of each other path that leads to its file (<see cref="AlongLinks"/>), then one of each file that builds by what is below it (<see cref="BuildingBelow"/>): what its tests are chosen by.</summary>
    private IEnumerable<GraphAffecting> Beginnings(GraphAffecting change)
        => change.Rebound || !_buildingBelow.TryGetValue(change.Path, out var files) ? AlongLinks(change) : AlongLinks(change).Concat(files.Select(path => new GraphAffecting(path)));

    /// <summary>
    /// Of each of <paramref name="folders"/>, paths what is below which the view holds nothing of, the project files, and the files projects import, that build by a place below it: whose build references a project there
    /// (<see cref="ExtractBuilt.Elsewhere"/>, or a reference the view holds no more of) or compiles a file there (<see cref="ExtractBuilt.Files"/>), or that say they take in files of a language there (<see cref="CodeFileSet.Named(string, FileExtract)"/>), by a glob that may match one too - of a file that stands above the place itself only
    /// one that names it, for what its project takes in where it stands is told as of any file there. In order.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<string>> BuildingBelow(CodebaseGraphQueries queries, IReadOnlyList<string> folders)
    {
        if (folders.Count == 0)
        {
            return [];
        }

        var comparison = queries.Root.Paths.Equals("a", "A") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var comparer = StringComparer.FromComparison(comparison);

        // Each place a file builds by, as its path is written with a separator after it, in order, so those below a folder stand together; and by its folder each glob, which may match a file below one it does not name.
        var places = new List<(string Place, string File)>();
        var globs = new Dictionary<string, List<(GlobPattern Glob, string File)>>(comparer);

        foreach (var path in Work.Each(CodebaseAffectedLacks.FilesOfProjects(queries).Concat(queries.Files.Where(SaysWhatProjectsTakeIn).Select(file => file.Key)).Distinct(StringComparer.Ordinal)))
        {
            if (queries.ExtractOf(path) is not { } extract)
            {
                continue;
            }

            places.AddRange((extract.Built?.Elsewhere ?? []).Concat(extract.Built?.Files ?? []).Concat((extract.Built?.References ?? []).Where(at => queries.ExtractOf(at) is null)).Select(at => (at + "/", path)));

            foreach (var set in CodeFileSet.Named(path, extract).Where(set => queries.Affecting.LanguagesOf(set.Pattern).Count > 0))
            {
                places.Add((set.Directory + "/", path));

                if (GlobPattern.IsPattern(set.Pattern))
                {
                    (globs.TryGetValue(set.Directory, out var those) ? those : globs[set.Directory] = []).Add((GlobPattern.OfFiles(set.Pattern), path));
                }
            }
        }

        places.Sort((one, other) => comparer.Compare(one.Place, other.Place));
        return folders.ToDictionary(folder => folder, folder => (IReadOnlyList<string>)[.. Of(folder).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], StringComparer.Ordinal);

        // As the implementation that read the file says of it.
        static bool SaysWhatProjectsTakeIn(KeyValuePair<string, CodeGraphFileEntry> file)
            => file.Value.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language)?.SaysWhatProjectsTakeIn(file.Key) == true;

        IEnumerable<string> Of(string folder)
        {
            var (begins, first, past) = ($"{folder}/", 0, places.Count);

            while (first < past)
            {
                Work.Step();
                var middle = first + ((past - first) / 2);
                (first, past) = comparer.Compare(places[middle].Place, begins) < 0 ? (middle + 1, past) : (first, middle);
            }

            for (; first < places.Count && places[first].Place.StartsWith(begins, comparison); first++)
            {
                Work.Step();
                yield return places[first].File;
            }

            var below = GlobPattern.Below(folder);

            for (var above = folder; above.Length > 0;)
            {
                above = CodeGraphIds.DirectoryOf(above);

                foreach (var (glob, file) in Work.Each(globs.GetValueOrDefault(above) ?? []))
                {
                    if (CodeGraphIds.DirectoryOf(file) is { Length: > 0 } stands && !begins.StartsWith($"{stands}/", comparison) && glob.Overlaps(below, comparison))
                    {
                        yield return file;
                    }
                }
            }
        }
    }

    /// <summary>The doubt of <paramref name="path"/>, which leads to the changed file <paramref name="file"/>.</summary>
    private static GraphAffectedDoubt LedDoubt(string path, string file)
        => new(GraphAffectedDoubts.NotRead, path, $"it leads to '{file}', which changed, by a link the graph does not follow");

    /// <summary>
    /// The doubt of each file the change took out that a build may have compiled though nothing says which, as the implementations of the languages say
    /// (<see cref="ICodeGraphExtractor.CompiledByNone"/>).
    /// </summary>
    private IEnumerable<GraphAffectedDoubt> TakenOut(IReadOnlyList<GraphAffecting> changes)
    {
        var gone = changes.Where(change => !change.Rebound && !_queries.Files.ContainsKey(change.Path)).Select(change => change.Path).Distinct(StringComparer.Ordinal).ToList();

        if (gone.Count == 0)
        {
            return [];
        }

        var taken = new CodeFilesTakenOut(gone, CodebaseAffectedLacks.Standing(_queries), path => _queries.Affecting.BuildersOf(path).Count > 0);
        return CodeGraphExtractors.OfThisBuild.All.SelectMany(extractor => extractor.CompiledByNone(taken)).Select(file => new GraphAffectedDoubt(GraphAffectedDoubts.Unheld, file.Path, file.Why));
    }

    /// <summary>The doubt of the file at <paramref name="path"/> its resolver's mark <paramref name="mark"/> says it did not bind whole, in its resolver's words.</summary>
    private static GraphAffectedDoubt UnboundDoubt(string path, ExtractDynamic mark)
        => new(GraphAffectedDoubts.Unbound, path, $"it {CodeGraphResolverMarks.Said(mark.Kind)} - {mark.Why} - so " + (mark.ToolFailed
            ? "where a change is in it, or in a file it imports at any remove, every test of each file that imports it runs"
            : "what it names that is not bound chooses no test"));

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
        };

        static string Another(GraphBefore one)
            => one.Revision == 0 && one.Extractors.Count == 0 ? "a record that names no build"
                : $"linker's revision {one.Revision.ToString(CultureInfo.InvariantCulture)}, extractors {string.Join(", ", one.Extractors)}";
    }

    /// <summary>
    /// The doubts <paramref name="change"/> is itself, as <paramref name="queries"/>' view says them of its file: where it
    /// does not hold what is in it, where its resolver did not bind it whole, and where the change may be of what of it was not read - of what stands in its
    /// declaration, or, where the view holds no such one, anywhere in the file, which may hold its code still.
    /// </summary>
    /// <param name="queries">What the view answers.</param>
    /// <param name="change">The change.</param>
    /// <param name="lacking">Whether the file is bound to nothing with its whole project, which is said once of it all (<see cref="Lacking"/>).</param>
    private static IEnumerable<GraphAffectedDoubt> MetBy(CodebaseGraphQueries queries, GraphAffecting change, bool lacking)
    {
        var (path, id) = (change.Path, change.Id);

        if (!queries.Files.TryGetValue(path, out var entry))
        {
            yield break;
        }

        switch (entry.State)
        {
            case var linked when CodeFileStates.Declares(linked) && (queries.IsUnheld(path) || queries.ExtractOf(path) is null):
                yield return Doubt(GraphAffectedDoubts.NotRead, NotReadBack);
                yield break;

            case var linked when CodeFileStates.Declares(linked):
                break;

            case CodeFileStates.Generated:
                yield return Doubt(GraphAffectedDoubts.NotRead, "it is generated code, which the graph does not link");
                yield break;

            // What is in a binary file is nothing but what reads it.
            case CodeFileStates.Binary:
                yield break;

            case CodeFileStates.Link or CodeFileStates.Submodule:
                yield return Doubt(GraphAffectedDoubts.NotRead, $"it is a {entry.State}, which the graph does not follow");
                yield break;

            default:
                yield return Doubt(GraphAffectedDoubts.NotRead, CouldNotRead(entry));
                yield break;
        }

        var extract = queries.ExtractOf(path)!;

        if (extract.Unread is { } language)
        {
            yield return Doubt(GraphAffectedDoubts.UnreadLanguage, $"it is {language}, which no implementation of the graph reads, nor its tests");
        }
        else if (entry.State == CodeFileStates.Listed && CodeGraphExtractors.OfThisBuild.ClaimantsOf(path) is { Count: > 0 } claimed)
        {
            yield return Doubt(GraphAffectedDoubts.UnreadLanguage, $"codebaseGraph.languages leaves out what would read it: {ReportText.Listed(claimed.Select(claim => claim.Extractor.Language), "or")}");
        }

        foreach (var mark in extract.Marks.Where(mark => !lacking && CodeGraphResolverMarks.IsWholeFile(mark.Kind)).Take(1))
        {
            yield return UnboundDoubt(path, mark);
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

        GraphAffectedDoubt Doubt(string kind, string why) => new(kind, path, why);
    }

    // ---- What is said ----

    /// <summary><paramref name="first"/> and each node <paramref name="steps"/> lead to from it, one after another: a place of no node is passed over, and places of one node are one.</summary>
    private List<GraphAffectedStep> Said(GraphAffectedStep first, IReadOnlyList<GraphStep> steps)
    {
        var said = new List<GraphAffectedStep> { first };

        for (var at = 0; at < steps.Count; at++)
        {
            if (Onward(said[^1], at == 0 ? null : steps[at - 1].To, steps[at]) is { } next)
            {
                said.Add(next);
            }
        }

        return said;
    }

    /// <summary>The node <paramref name="step"/> leads to, as it stands to the one before it; null where it leads to none, to that one, or to one that stands for others, which is no declaration (<see cref="CodeGraphGeneratedMember.StandsForOthers"/>): what names it names each of those. One reached by a name several files define, from a file that defines none (<see cref="CodebaseAffectedPlaces.Either"/>), says so: which of them it is bound to is its program's to say.</summary>
    /// <param name="before">The node before it.</param>
    /// <param name="from">The place the step is from; null of the change's own.</param>
    /// <param name="step">The step.</param>
    private GraphAffectedStep? Onward(GraphAffectedStep before, string? from, GraphStep step)
    {
        if (_places.NodeOf(step.To) is not { } id || id == before.Id || CodeGraphGeneratedMember.StandsForOthers(id))
        {
            return null;
        }

        var said = CodebaseAffectedPlaces.Said(step, before.Name);
        return new GraphAffectedStep(id, _places.NameAt(step.To), from is not null && _places.DefinersOf(from) is > 1 and var files ? $"{said}, one of {files.ToString(CultureInfo.InvariantCulture)} files that define it" : said);
    }

    private GraphAffectedStep StepOf(GraphAffecting change)
    {
        var id = change.Id ?? CodeGraphIds.FileId(change.Path);
        return new GraphAffectedStep(id, _places.NameOf(change), _queries.KindOfNode(id) is null ? "taken out" : "changed");
    }
}

/// <summary>One change whose affected tests are asked (<see cref="CodebaseAffected.Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore}, IReadOnlyList{GraphAffectedDoubt})"/>).</summary>
/// <param name="Path">The file it is in, relative to the tree with forward separators - where it was, for what it takes out.</param>
public sealed record GraphAffecting(string Path)
{
    /// <summary>
    /// The declaration it changes, adds or takes out, by id; <see langword="null"/> where it is the file's: one it adds or
    /// takes out, or code of it outside every declaration.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// What of its declaration changed (<see cref="CodebaseCodeChanges"/>): <see cref="Making"/>, <see cref="Own"/>, <see cref="Printed"/>,
    /// <see cref="MakingAndPrinted"/>, <see cref="Layout"/>, or
    /// <see langword="null"/> - a type's head, which what makes it, names it and is built on it meets; a member with a value it
    /// is made with, which what makes its type meets too; and any part, where that is not told.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Part { get; init; }

    /// <summary>Whether its code stands as it was and a reference of it binds to another declaration: the text of its file is not changed by it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Rebound { get; init; }

    /// <summary>
    /// The names, one space between, its code writes that bind otherwise than they did and have a say in what a variable of its file is given as
    /// the file is loaded (<see cref="ExtractReference.Way"/>): what reads that variable meets it too. <see langword="null"/> where none does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Names { get; init; }

    /// <summary>Only what runs as a value of a type is made: its primary constructor.</summary>
    public const string Making = "making";

    /// <summary>Only what a member's own code says and does, and nothing its type is made with.</summary>
    public const string Own = "own";

    /// <summary>Only how a value of the type lies in memory: a field put in, taken out, moved or given another type.</summary>
    public const string Layout = "layout";

    /// <summary>Only the order a record's values are declared in, which what its compiler prints one by goes by.</summary>
    public const string Printed = "printed";

    /// <summary>What runs as a value is made, and the order its values are declared in: <see cref="Making"/> and <see cref="Printed"/>, and nothing else of the type.</summary>
    public const string MakingAndPrinted = "making, printed";
}

/// <summary>
/// What changes made together changed was before them, as far as it is so no more (<see cref="CodebaseAffected.Before"/>):
/// kept with the changes, since no later view can say it. Each place is named as a walk names it
/// (<see cref="CodebaseAffectedPlaces"/>), and kept once for all the changes. It names the build of the graph that made
/// it (<see cref="Revision"/>, <see cref="Extractors"/>): one of another build is kept as none (<see cref="OfThisBuild"/>).
/// </summary>
/// <param name="Changes">What each change changed was, once each.</param>
/// <param name="Steps">The steps a place had and has no more, by the place.</param>
public sealed record GraphBefore(IReadOnlyList<GraphWas> Changes, IReadOnlyDictionary<string, IReadOnlyList<GraphStep>> Steps)
{
    /// <summary>The linker's revision (<see cref="CodeGraphLinker.Revision"/>) the record was made with; 0 where it names none.</summary>
    public int Revision { get; init; }

    /// <summary>Each extractor the record was made with, its language and its version; none where it names none.</summary>
    public IReadOnlyList<string> Extractors { get; init; } = [];

    /// <summary>
    /// What a language's resolver lacked to bind the files compared as a side of the changes held them, with those files, and to bind a project of the
    /// view before them, whether or not the view with them binds it, with a file of each project left so (<see cref="CodebaseAffectedLacks.OfASide"/>); null where each side was bound.
    /// What named what the changes took away of them is then not known, so every test of their projects, and of each project built on one, is taken.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GraphLacking>? Lacking { get; init; }

    /// <summary>The extractors of this build, each its language and its version, in order of the languages.</summary>
    internal static IReadOnlyList<string> ThisBuild { get; } = [.. CodeGraphExtractors.OfThisBuild.All.Select(extractor => $"{extractor.Language} {extractor.Version.ToString(CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal)];

    /// <summary>The record with <paramref name="lacking"/> beside what it says was lacking (<see cref="Lacking"/>).</summary>
    internal GraphBefore Lacks(IReadOnlyList<GraphLacking> lacking) => lacking.Count == 0 ? this : this with { Lacking = GraphLacking.Together((Lacking ?? []).Concat(lacking)) };

    /// <summary>Whether the record was made by this build of the graph: its linker's revision and its extractors.</summary>
    internal bool OfThisBuild() => Revision == CodeGraphLinker.Revision && Extractors.SequenceEqual(ThisBuild);
}

/// <summary>What one change changed was before it.</summary>
/// <param name="Change">The change.</param>
/// <param name="Held">Whether the view before it held what it names: not where it adds that.</param>
/// <param name="Began">The steps the change began with and does no more.</param>
public sealed record GraphWas(GraphAffecting Change, bool Held, IReadOnlyList<GraphStep> Began);

/// <summary>
/// One test a change reaches, as one type runs it, with all a runner needs to say which unit of its own listing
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
    /// The files that run it, relative to the tree with forward separators: those that declare the type that runs it - its project's, where
    /// only generated code does; where
    /// no type declares it, the files of the code that calls the function it is made in for its caller
    /// (<see cref="CodebaseAffectedIndex.CalledIn"/>), else its own.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// Whether each of <see cref="Files"/> is built only where what is not seen takes it in - only projects kept whole hold
    /// it, or every project above it that builds its language leaves it out by its own items
    /// (<see cref="CodebaseAffectedIndex.IsBuiltUntold"/>): a runner's listing says whether it is built at all.
    /// </summary>
    public bool BuiltUntold { get; init; }
}

/// <summary>A type a file declares, by its name.</summary>
/// <param name="Scope">The scope it is declared in, as its language writes it; null for none.</param>
/// <param name="Types">Its own name, after that of each type it is declared in, outermost first.</param>
/// <param name="Files">The files that declare it, relative to the tree with forward separators.</param>
public sealed record GraphDeclaredType(string? Scope, IReadOnlyList<string> Types, IReadOnlyList<string> Files);

/// <summary>What a language's resolver lacked to bind a project the changes come to (<see cref="CodebaseAffected.Lacking"/>).</summary>
/// <param name="Lack">What was lacking.</param>
/// <param name="Projects">The file of each project taken whole for it, its own and each built on it, relative to the tree with forward separators, in order; one at least.</param>
/// <param name="Files">The files they are built of, in order.</param>
/// <param name="Types">Each type they declare: one may run a test the graph does not know of it, which it inherits, or whose mark only a binding tells.</param>
/// <param name="Frameworks">The frameworks a test of theirs may be of (<see cref="CodeTestFrameworks.Of"/>); none where it may be of any.</param>
/// <param name="Changes">The changes that come to them.</param>
public sealed record GraphLackingReached(ExtractLack Lack, IReadOnlyList<string> Projects, IReadOnlyList<string> Files, IReadOnlyList<GraphDeclaredType> Types, IReadOnlyList<string> Frameworks, IReadOnlyList<GraphAffecting> Changes)
{
    /// <summary>Those of <see cref="Projects"/> that are bound, and taken whole as what they are built on is not all told by their project files (<see cref="CodebaseAffectedIndex.Unseen"/>).</summary>
    public IReadOnlyList<string> Unseen { get; init; } = [];

    /// <summary>Those of <see cref="Projects"/> whose code no implementation reads (<see cref="CodebaseAffectedIndex.UnreadLanguageOf"/>), or built of a file that was not read (<see cref="CodebaseAffectedIndex.IsUnread"/>): what types they declare, and which of them are tests, is not told.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];
}

/// <summary>What a language's resolver lacked, of whose language changed files no project the graph reads builds (<see cref="CodebaseAffected.Unstated"/>).</summary>
/// <param name="Lack">What was lacking.</param>
/// <param name="Files">Those files, relative to the tree with forward separators; one at least.</param>
/// <param name="Languages">The languages of the files so left bound to nothing, by their implementations' names.</param>
public sealed record GraphUnstated(ExtractLack Lack, IReadOnlyList<string> Files, IReadOnlyList<string> Languages);

/// <summary>What a language's resolver lacked to bind a project, with each file it left bound to nothing (<see cref="CodebaseAffectedIndex.Lacking"/>).</summary>
/// <param name="Lack">What was lacking.</param>
/// <param name="Files">The files, relative to the tree with forward separators, in order.</param>
public sealed record GraphLacking(ExtractLack Lack, IReadOnlyList<string> Files)
{
    /// <summary>Whether it is of <see cref="Files"/> alone, which were not read, and not of every file of the language: never kept.</summary>
    [JsonIgnore]
    public bool FilesAlone { get; init; }

    /// <summary>Each lack of <paramref name="lacks"/> once, with every file of it, in order.</summary>
    /// <param name="lacks">Lacks, one of them as often as it was met.</param>
    public static IReadOnlyList<GraphLacking> Together(IEnumerable<GraphLacking> lacks)
        => [.. lacks.GroupBy(lack => lack.Lack)
            .Select(lack => new GraphLacking(lack.Key, [.. lack.SelectMany(one => one.Files).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]))
            .OrderBy(lack => lack.Lack.Language, StringComparer.Ordinal)
            .ThenBy(lack => lack.Lack.Project, StringComparer.Ordinal)
            .ThenBy(lack => lack.Lack.Why, StringComparer.Ordinal)];
}

/// <summary>A file in which what changed comes to its end (<see cref="CodebaseAffected.Files"/>).</summary>
/// <param name="Path">The file, relative to the tree with forward separators.</param>
/// <param name="Begins">Whether a program made of it runs what changed as it begins or loads; not where it only declares a function nothing of the view calls.</param>
/// <param name="Changes">The changes that come to it, one list for every file the same ones do.</param>
/// <param name="Way">The best path to it, from a change.</param>
public sealed record GraphAffectedFile(string Path, bool Begins, IReadOnlyList<GraphAffecting> Changes, IReadOnlyList<GraphAffectedStep> Way)
{
    /// <summary>Each place in the file where what changed comes to its end.</summary>
    public IReadOnlyList<GraphAffectedEnd> Ends { get; init; } = [];
}

/// <summary>A place where what changed comes to its end (<see cref="GraphAffectedFile.Ends"/>).</summary>
/// <param name="At">Where it is among <see cref="CodebaseAffected.Places"/>.</param>
/// <param name="Begins">Whether a program begins there or runs it as it does; not where it is a function nothing of the view calls.</param>
public sealed record GraphAffectedEnd(int At, bool Begins)
{
    /// <summary>Whether what is there runs as what holds it is loaded, whatever begins the program: a constructor's attribute, a value made at the start.</summary>
    public bool Loads { get; init; }
}

/// <summary>A place on a way from a change to where it comes to its end (<see cref="CodebaseAffected.Places"/>).</summary>
/// <param name="Files">The files what is there stands in; none for a place of no one file.</param>
/// <param name="From">Each step to it.</param>
public sealed record GraphAffectedPlace(IReadOnlyList<string> Files, IReadOnlyList<GraphAffectedLink> From)
{
    /// <summary>
    /// Where several files each define what is named there, those files, a change coming to each or not: a program holds one of the
    /// definitions, each of which steps to the place. None of any other place.
    /// </summary>
    public IReadOnlyList<string> Defined { get; init; } = [];
}

/// <summary>A step to a place (<see cref="GraphAffectedPlace"/>): from another place, or from a change.</summary>
/// <param name="Place">Where the place it is from is among <see cref="CodebaseAffected.Places"/>; <see langword="null"/> for a step from a change.</param>
/// <param name="Change">Where the change it is from is among <see cref="CodebaseAffected.Changes"/>; <see langword="null"/> for a step from a place.</param>
/// <param name="Said">What a path says of it: the change itself first, where it is from one; then the node it leads to, where it is of one.</param>
public sealed record GraphAffectedLink(int? Place, int? Change, IReadOnlyList<GraphAffectedStep> Said)
{
    /// <summary>What stands in what a step is said by for the name of the node the way that takes it names before it.</summary>
    public const string Before = "\u0001";
}

/// <summary>The kinds of what could not be told (<see cref="GraphAffectedDoubt.Kind"/>), none of which chooses a test but <see cref="Lacking"/>, and <see cref="Unbound"/> of a file its language's tool failed on.</summary>
public static class GraphAffectedDoubts
{
    /// <summary>Nothing says what reached the changed file or declaration before the change, or neither the view nor the one before it holds it.</summary>
    public const string Unheld = "unheld";

    /// <summary>
    /// The graph does not hold what is in the changed file, or links nothing of it; or it holds a file of the view as read
    /// and no extract of it that reads (<see cref="CodebaseGraphQueries.Unheld"/>), or as given to no implementation where
    /// one it uses claims it (<see cref="CodebaseGraphQueries.Untold"/>).
    /// </summary>
    public const string NotRead = "notRead";

    /// <summary>The changed file is code in a language nothing reads, its tests among it.</summary>
    public const string UnreadLanguage = "unreadLanguage";

    /// <summary>Some of the changed file or declaration was not read, and the change may be of that.</summary>
    public const string UnreadCode = "unreadCode";

    /// <summary>
    /// What changed of the file - of the tree, where it names none - could not be told, so anything of it may have: never
    /// one the graph finds, but one given it of what the view cannot see (<see cref="CodebaseAffected.Of(CodebaseGraphQueries, IReadOnlyList{GraphAffecting}, IReadOnlyList{GraphBefore}, IReadOnlyList{GraphAffectedDoubt})"/>).
    /// </summary>
    public const string Untold = "untold";

    /// <summary>A file no compiler could bind, or a changed one bound in part (<see cref="CodeGraphResolverMarks.IsWholeFile"/>): what its code names is not known, or not all of it.</summary>
    public const string Unbound = "unbound";

    /// <summary>
    /// Places of the tree write the name of a changed declaration and are bound to nothing - a template's parameter, or a value, says there what
    /// is meant (<see cref="ExtractDynamic.Unbound"/>): said once a changed file, with how many.
    /// </summary>
    public const string UnboundName = "unboundName";

    /// <summary>
    /// A language's resolver lacked what binds a project the changes come to - its tool is not installed here, or failed, or could
    /// not be isolated - or no implementation reads the language its project file builds, or a changed file of it could not be read, so nothing says which tests they reach through it: every test of it and of each project built on it is
    /// reached (<see cref="CodebaseAffected.Lacking"/>), and a leg runs whole, where no project says what is built on it (<see cref="CodebaseAffected.Unstated"/>). The one
    /// kind that chooses tests, for it is of all of a project's at once.
    /// </summary>
    public const string Lacking = "lacking";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [Unheld, NotRead, UnreadLanguage, UnreadCode, Untold, Unbound, UnboundName, Lacking];
}

/// <summary>One thing that could not be told of what a change affects.</summary>
/// <param name="Kind">What could not be told (<see cref="GraphAffectedDoubts"/>).</param>
/// <param name="Path">
/// The file it is of, relative to the tree with forward separators; empty where one given of what could not be told
/// (<see cref="GraphAffectedDoubts.Untold"/>) is of no one file.
/// </param>
/// <param name="Why">Why, as a clause that follows the name of what it is of.</param>
public sealed record GraphAffectedDoubt(string Kind, string Path, string Why)
{
    /// <summary>Whether what the change moved or took away there stood for what is below it, which the projects it stands in may compile and no view holds: a link, or a submodule. Never kept.</summary>
    [JsonIgnore]
    public bool Below { get; init; }

    /// <summary>The declaration it is of, by id; <see langword="null"/> where it is of the file.</summary>
    public string? Id { get; init; }
}

/// <summary>One node on a path from a change.</summary>
/// <param name="Id">The node, by id; a change's own, whether or not the view holds it.</param>
/// <param name="Name">How a path names it: a file's path, a declaration's qualified name.</param>
/// <param name="Said">How it stands to the one before it, as a clause that follows its name - <c>calls Cart.Add</c>; of the first, whether it was changed or taken out.</param>
public sealed record GraphAffectedStep(string Id, string Name, string Said);
