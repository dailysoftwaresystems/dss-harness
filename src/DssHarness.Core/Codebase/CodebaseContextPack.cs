using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase;

/// <summary>What a step's context pack starts from: a reason step's <c>graphFrom</c>.</summary>
public enum ContextPackFrom
{
    /// <summary>What the step's prompt names, the working sets it is given and the files it writes.</summary>
    Task,

    /// <summary>What the step's work item changed itself - or, of a step of none, what its tree changed against its base - and that change's impact set first, then what the task gives.</summary>
    Changes,
}

/// <summary>
/// One node of a working set a step's pack is given: a seed of the weight of one named exactly, an edited one above the
/// rest, each weighed by how often the work touched it.
/// </summary>
/// <param name="Id">The node's id.</param>
/// <param name="Edited">Whether the step that worked with it edited it.</param>
public sealed record ContextPackWorked(string Id, bool Edited)
{
    /// <summary>
    /// How many times the work touched it, every working set it is given in counted, at least once: each touch past the
    /// first raises its weight by a part of what is left of one, so a node touched more weighs more, and an edited one
    /// stays above every one that was not.
    /// </summary>
    public int Uses { get; init; } = 1;
}

/// <summary>
/// One site or home of a class of the work item a step's prompt shows the classes of: the path it stands at, the
/// declaration it is - a configuration entry by its key path, a literal by its text in its quotes; empty only where the
/// site is a whole file - and whether it is
/// the class's one home.
/// </summary>
/// <param name="Path">The path the site stands at, relative to the tree.</param>
/// <param name="Symbol">The declaration at the site, as the source writes it; null or empty where the site is its whole file.</param>
/// <param name="Home">Whether the site is the class's one home.</param>
public sealed record ContextPackClosure(string Path, string? Symbol, bool Home);

/// <summary>What a step's context pack is made from, beside the view: its task's text, its read rule, and what the step says of its work.</summary>
/// <param name="Prompt">
/// The step's task as its prompt was handed it: the request, the plan item, each upstream output it reads - the values
/// its template was filled with, never the template's own words, which every run of the workflow is given alike.
/// </param>
/// <param name="MayRead">Whether the step's read rule lets a file be read, by its path relative to the tree: a node of a file it does not is left out, never named, and counted.</param>
public sealed record ContextPackRequest(string Prompt, Func<string, bool> MayRead)
{
    /// <summary>What the pack starts from.</summary>
    public ContextPackFrom From { get; init; } = ContextPackFrom.Task;

    /// <summary>
    /// The estimated tokens of a page of the pack (<see cref="EstimatedTokens"/>): page 1 is what the first message of a
    /// step that pushes its pack holds, and every later page is the pack going on, at the same size; 0 gives no pack.
    /// </summary>
    public int Tokens { get; init; } = CodebaseContextPack.DefaultTokens;

    /// <summary>
    /// Whether the step may ask the graph tool for the pack's later pages - its graph is <c>tools</c> - which the pack's
    /// last line then says how to; where it may not, the line says that the rest is on pages a step with the tool reaches.
    /// </summary>
    public bool Asks { get; init; } = true;

    /// <summary>
    /// Whether the step's <c>writes</c> covers a file, by its path relative to the tree - the step's policy's own rule
    /// (<c>AgentPolicy.StepWrites</c>): the declarations of each file it covers are seeds. None where the step names no writes.
    /// </summary>
    public Func<string, bool> Writes { get; init; } = _ => false;

    /// <summary>The nodes of the working sets the step is given, in the order they are given.</summary>
    public IReadOnlyList<ContextPackWorked> Worked { get; init; } = [];

    /// <summary>
    /// Every site and home of the classes of the work item the step goes on with, where its prompt shows them: each
    /// site's declaration a seed of the weight of a named symbol - its file's declarations at a named file's, where it
    /// names no symbol or its file carries none by that name - so a fresh agent's pack holds every site's declaration,
    /// not only those near the defect. Empty for a step whose prompt shows no class.
    /// </summary>
    public IReadOnlyList<ContextPackClosure> Closure { get; init; } = [];

    /// <summary>
    /// What the tree holds otherwise than its base, where it was read: the files that differ (<see cref="ICodebaseGraphService.DifferingAsync"/>,
    /// a step of either kind) and, under <see cref="ContextPackFrom.Changes"/>, the declarations that lead the pack
    /// (<see cref="ICodebaseGraphService.ChangesAsync"/>) - or, under that and of a step of a work item, what the item changed
    /// itself (<see cref="Orchestration.Flow.ItemChanges"/>).
    /// </summary>
    public CodebaseGraphChanges? Changes { get; init; }

    /// <summary>Why the tree's changes could not be read, where the pack starts from them and they could not; the pack is then made from the task, and its first line says why.</summary>
    public string? ChangesUnread { get; init; }
}

/// <summary>
/// A step's context pack: its page 1 - the text pushed at the head of its first message where its step pushes its pack,
/// and the first page the graph tool's <c>pack</c> serves where it does not - what it was made of, and the pages after
/// it, each laid as it is first asked for, the walk going on from where the page before it ended (<see cref="Page"/>).
/// </summary>
/// <param name="Text">Page 1, line by line: its first line, the nodes, its last line; empty where the pack's page size is 0, or too small to hold its first and last lines.</param>
/// <param name="Seeds">The nodes it was seeded from, each once, with why: what the step's records say it started from.</param>
/// <param name="Nodes">The nodes page 1 lists, by id, each once, in the order it lists them.</param>
/// <param name="Lines">Each line page 1 lists a node or a declaration taken out by, in order, as it writes it: what a delta gives of the pack a conversation was not given.</param>
/// <param name="Tokens">Page 1's estimated tokens (<see cref="EstimatedTokens"/>).</param>
/// <param name="Refused">How many nodes the step's read rule left out of the walk as page 1 was laid.</param>
public sealed record ContextPack(string Text, IReadOnlyList<ContextPackSeed> Seeds, IReadOnlyList<string> Nodes, IReadOnlyList<ContextPackLine> Lines, int Tokens, int Refused)
{
    /// <summary>The pack's pages, page 1 among them; null where it has none.</summary>
    internal GraphTextPages? Paged { get; init; }

    /// <summary>Whether a page follows page 1: the pack goes on past what the first message holds.</summary>
    public bool More => Paged?.Page(1) is { Last: false };

    /// <summary>
    /// Page <paramref name="page"/> of the pack, from 1: laid the first time it is asked, after those before it, from the view
    /// the pack was made of - as that stood then, whatever was edited or synced since - and read from what was laid after;
    /// null where the pack ends before it, or has no page at all.
    /// </summary>
    /// <param name="page">The page asked, from 1.</param>
    public GraphTextPage? Page(int page) => Paged?.Page(page);
}

/// <summary>One line of a pack that lists a node, or a declaration taken out.</summary>
/// <param name="Id">The node it lists; null for a declaration taken out of a file, as the base held it there.</param>
/// <param name="Text">The line as the pack writes it, its relation and marks with it.</param>
public sealed record ContextPackLine(string? Id, string Text);

/// <summary>One node a pack was seeded from.</summary>
/// <param name="Id">The node's id.</param>
/// <param name="Why">Why it is a seed: the heaviest of its seeds', as its line says it where no path reaches it with more - <c>named</c>, <c>edited before</c>, <c>matches the task</c>.</param>
public sealed record ContextPackSeed(string Id, string Why);

/// <summary>A text's estimated tokens: its UTF-8 bytes over <see cref="BytesPerToken"/>, rounded up - what sizes a pack's page, and what an answer's records say.</summary>
public static class EstimatedTokens
{
    /// <summary>The bytes one estimated token stands for.</summary>
    public const int BytesPerToken = 4;

    /// <summary>The estimated tokens of <paramref name="text"/>.</summary>
    /// <param name="text">A text.</param>
    public static int Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return OfBytes(System.Text.Encoding.UTF8.GetByteCount(text));
    }

    /// <summary>The estimated tokens of a text of <paramref name="bytes"/> UTF-8 bytes.</summary>
    /// <param name="bytes">How many bytes.</param>
    public static int OfBytes(long bytes) => (int)((bytes + BytesPerToken - 1) / BytesPerToken);
}

/// <summary>
/// The context pack (value 370) and change-first (value 371): the part of the graph a step's work touches, made at its
/// start from the view and what the step says alone - so the same step on the same tree is given the same pack - and
/// given in pages of the step's tokens, best first, page 1 pushed into its first message where its step pushes it and
/// every other page asked of the graph tool. Its seeds are what the prompt names exactly (a symbol or a path in backquotes, a qualified name, a handle, a
/// <c>path:line</c>), every site and home of the classes of the work item its prompt shows the classes of
/// (<see cref="ContextPackRequest.Closure"/>, each site's declaration at the weight of a named symbol, its file's at a
/// named file's where it names none the file carries), the working sets it is given, the declarations of the files its
/// <c>writes</c> covers and every node its words match, each weighed by how well it matches. From all of them at once a
/// walk goes best first over the edges <see cref="Walked"/> names, whole and with no count of hops: each node is reached
/// once, at its best score - its seed's weight halved at each edge, weighed by the edge's
/// confidence and shared among the neighbours of its kind the node it was reached from has, so a hub is gone through and
/// its many neighbours are ranked down by how many they are, never cut. Under <see cref="ContextPackFrom.Changes"/> the
/// declarations the work changed lead, then their impact set walked the same way from them - their tests first - then
/// what the task gives.
/// </summary>
public static partial class CodebaseContextPack
{
    /// <summary>
    /// The size of a page where a step says none: <c>graphPromptTokens</c>' default for a step at <c>map</c>, and the
    /// size of the pages a step at <c>tools</c> that pushes none asks of the graph tool's <c>pack</c>.
    /// </summary>
    public const int DefaultTokens = 3000;

    /// <summary>The weight of a node the prompt names exactly, or a working set carries.</summary>
    public const double NamedWeight = 4;

    /// <summary>The weight of a node a working set says was edited, and of a declaration the work changed: above every other seed.</summary>
    public const double EditedWeight = 5;

    /// <summary>The weight of each declaration of a file the prompt names.</summary>
    public const double FileWeight = 3;

    /// <summary>The weight of each declaration of a file the step's <c>writes</c> covers, and of each node a name several carry.</summary>
    public const double WrittenWeight = 2;

    /// <summary>The weight of the node the prompt's words match best; every other match weighs its score's part of it.</summary>
    public const double WordWeight = 2;

    /// <summary>The bytes a page keeps for its last line, whatever it says (<see cref="GraphTextPages.LastLineRoom"/>).</summary>
    public const int LastLineRoom = GraphTextPages.LastLineRoom;

    /// <summary>What a section of a pack's change-first lines that lists the files that could not be compared, and every doubt of which changed, is headed by.</summary>
    public const string NotCompared = "could not be compared:";

    /// <summary>
    /// The edges a walk follows, each with the side it is followed from: <c>calls</c> both ways, the type relations
    /// (<c>inherits</c> and <c>mixesIn</c>, <c>implements</c>, <c>overrides</c>, <c>dispatches</c>) both ways, <c>tests</c>
    /// both ways, and <c>references</c> from a node to the types it names.
    /// </summary>
    public static IReadOnlyList<(GraphSide Side, string Kind)> Walked { get; } =
    [
        (GraphSide.In, CodeEdgeKinds.Calls),
        (GraphSide.Out, CodeEdgeKinds.Calls),
        (GraphSide.Out, CodeEdgeKinds.Inherits),
        (GraphSide.In, CodeEdgeKinds.Inherits),
        (GraphSide.Out, CodeEdgeKinds.MixesIn),
        (GraphSide.In, CodeEdgeKinds.MixesIn),
        (GraphSide.Out, CodeEdgeKinds.Implements),
        (GraphSide.In, CodeEdgeKinds.Implements),
        (GraphSide.Out, CodeEdgeKinds.Overrides),
        (GraphSide.In, CodeEdgeKinds.Overrides),
        (GraphSide.Out, CodeEdgeKinds.Dispatches),
        (GraphSide.In, CodeEdgeKinds.Dispatches),
        (GraphSide.In, CodeEdgeKinds.Tests),
        (GraphSide.Out, CodeEdgeKinds.Tests),
        (GraphSide.Out, CodeEdgeKinds.References),
    ];

    /// <summary>
    /// The edges a change's impact set is walked over from the declarations it changed - those of
    /// <see cref="GraphRelations.Impact"/>, in its order: their tests, what calls or makes them, what reads, writes or names them, the members
    /// they override and that override them, their implementations and what dispatches to them, their derived types, and - of a file - what reads
    /// it and what imports it or takes it in - each from the node reached, to the end of the walk.
    /// </summary>
    public static IReadOnlyList<(GraphSide Side, string Kind)> Impacted { get; } = [.. GraphRelations.Impact.SelectMany(GraphRelations.Edges).Distinct()];

    /// <summary>
    /// What a change of <paramref name="changed"/> reaches: the one walk of a change's impact, which the change-first pack
    /// leads with and the <c>graph</c> tool's <c>impact</c> answers - best first over <see cref="Impacted"/> from every one
    /// of them at once, each node settled once at its best score, a change's tests carried whole and every other edge half,
    /// weighed by the edge's confidence and shared among the nodes of that edge's kind the node it was reached from reaches
    /// (<see cref="BestFirst"/>), so a hub is gone through and its many neighbours ranked down, never cut. The sources come
    /// first, then every node reached, each with the edge and the node its best path reached it by - a set of files and each
    /// node an answer passes over among them, which others are reached through and no answer lists
    /// (<see cref="CodebaseGraphQueries.IsListed"/>).
    /// </summary>
    /// <param name="queries">The view walked.</param>
    /// <param name="changed">The declarations changed, each with its weight and its order.</param>
    /// <param name="goesThrough">Whether a node reached, by its id, is listed and gone through: one the reader may not read is neither.</param>
    public static IEnumerable<GraphWalked> Impact(CodebaseGraphQueries queries, IEnumerable<GraphWalked> changed, Func<string, bool> goesThrough)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(goesThrough);

        return BestFirst(queries, changed, Impacted, impact: true, goesThrough);
    }

    /// <summary>
    /// The walk over <paramref name="edges"/> of <paramref name="queries"/>' view (<see cref="Walk"/>):
    /// a node <paramref name="goesThrough"/> refuses is neither settled nor gone through; one no answer lists
    /// (<see cref="CodebaseGraphQueries.IsListed"/>), which has nothing to read, is never asked of, and one an answer passes
    /// over (<see cref="CodebaseGraphQueries.IsPassed"/>) is no hop of its own.
    /// </summary>
    internal static IEnumerable<GraphWalked> BestFirst(CodebaseGraphQueries queries, IEnumerable<GraphWalked> sources, IReadOnlyList<(GraphSide Side, string Kind)> edges, bool impact, Func<string, bool> goesThrough, Func<IEnumerable<GraphWalked>>? later = null)
        => Walk(sources, id => queries.StepsPassing(id, edges), impact, id => !queries.IsListed(id) || goesThrough(id), queries.IsPassed, later);

    /// <summary>
    /// The one walk: from <paramref name="sources"/> by the <paramref name="steps"/> of each place reached, best first, as
    /// far as it is read: each place once, at its best score - its source's weight, at each step carried on by
    /// <see cref="Carried"/>, weighed by the step's confidence and shared among the places the one it was reached from
    /// reaches by its kind, so a hub's many neighbours are ranked down by how many they are and never cut. Ties go to the
    /// earlier source, then the fewer steps, then the id. A place <paramref name="goesThrough"/> refuses is not gone
    /// through at all. It keeps what it has reached and never reaches it again: linear in the steps it follows, its cycles
    /// among them, with no count of hops - a place settled and a step followed each a counted step. Each place it settles
    /// names the step and the place its best path reached it by,
    /// settled before it, as its score never rises along a path. A place is a node of the graph, or - where what a walk
    /// goes on by depends on how it came - a node and that (<see cref="CodebaseAffected"/>). A node
    /// <paramref name="isPassed"/> says is passed over - a set of candidates, a type's initialization - is a place on each side
    /// and for each kind of step it is come to by, and no hop of its own: it goes on by that side and that kind alone - from
    /// what it names to what names it, from what names it to each it names - each step carrying the score on whole, weighed by
    /// its confidence and shared among those it reaches, and each place it reaches is reached from the place before it, as sure
    /// as the less sure of the two steps - so a reference that may be any of several declarations reaches each as it would had
    /// it an edge to each, a constructor each member its type's initialization runs so too, and one member reaches another
    /// through what names them both, never through the node passed over alone.
    /// </summary>
    /// <param name="sources">Where it begins, each with its weight and its order.</param>
    /// <param name="steps">The steps of a place, by its id.</param>
    /// <param name="impact">Whether it walks a change's impact, whose tests lead.</param>
    /// <param name="goesThrough">Whether a place reached is settled and gone through, by its id.</param>
    /// <param name="isPassed">Whether a place is passed over, by its id.</param>
    /// <param name="later">
    /// Sources given only where the walk comes to them, each of <see cref="WordWeight"/> at most and of an order after every
    /// one of <paramref name="sources"/>: asked once, as nothing of that weight is left to settle, so the walk is the one it
    /// would be with them given at its beginning. Null where there are none.
    /// </param>
    internal static IEnumerable<GraphWalked> Walk(IEnumerable<GraphWalked> sources, Func<string, IReadOnlyList<GraphStep>> steps, bool impact, Func<string, bool> goesThrough, Func<string, bool> isPassed, Func<IEnumerable<GraphWalked>>? later = null)
    {
        var queue = new PriorityQueue<GraphWalked, GraphWalked>(ReachOrder.Instance);
        var best = new Dictionary<string, GraphWalked>(StringComparer.Ordinal);
        var settled = new HashSet<string>(StringComparer.Ordinal);

        // The place a node is when come to by a step: one passed over one on each side and for each kind, every other node one.
        string PlaceOf(string id, GraphStep? by) => by is not null && isPassed(id) ? $"{id}\n{(by.Side == GraphSide.In ? "in" : "out")}\n{by.Kind}" : id;

        void Offer(GraphWalked reach)
        {
            var place = PlaceOf(reach.Id, reach.By);

            if (settled.Contains(place) || (best.TryGetValue(place, out var had) && ReachOrder.Instance.Compare(reach, had) >= 0))
            {
                return;
            }

            best[place] = reach;
            queue.Enqueue(reach, reach);
        }

        foreach (var source in sources)
        {
            Offer(source);
        }

        while (true)
        {
            if (later is not null && !(queue.TryPeek(out var next, out _) && next.Score >= WordWeight))
            {
                foreach (var source in later())
                {
                    Offer(source);
                }

                later = null;
            }

            if (!queue.TryDequeue(out var reach, out _))
            {
                yield break;
            }

            // A reach a better one came after is passed over: a place is settled once, at its best.
            if (!settled.Add(PlaceOf(reach.Id, reach.By)))
            {
                continue;
            }

            Work.Step();
            yield return reach;

            var onward = steps(reach.Id);
            var degrees = onward.GroupBy(step => (step.Side, step.Kind)).ToDictionary(kind => kind.Key, kind => kind.Select(step => step.To).Distinct(StringComparer.Ordinal).Count());
            var passed = reach is { By: { } entered, From: { } before } && isPassed(reach.Id) ? (Entered: entered, Before: before) : default((GraphStep Entered, string Before)?);

            foreach (var step in onward)
            {
                Work.Step();

                // A node passed over goes on by the side and the kind it was come to by alone.
                var through = passed is { } came && came.Entered.Side == step.Side && string.Equals(came.Entered.Kind, step.Kind, StringComparison.Ordinal);

                if ((passed is not null && !through) || settled.Contains(PlaceOf(step.To, step)) || !goesThrough(step.To))
                {
                    continue;
                }

                var score = reach.Score * (through ? 1 : Carried(step.Kind, impact)) * Confidence(step.Confidence) / degrees[(step.Side, step.Kind)];

                Offer(through
                    ? new GraphWalked(step.To, score, reach.Order, reach.Hop) { By = step with { Confidence = CodeConfidences.Weaker(passed!.Value.Entered.Confidence, step.Confidence) }, From = passed.Value.Before }
                    : new GraphWalked(step.To, score, reach.Order, reach.Hop + 1) { By = step, From = reach.Id });
            }
        }
    }

    /// <summary>Makes the pack of <paramref name="request"/> from <paramref name="queries"/>' view: its page 1, and each later page once it is asked.</summary>
    /// <param name="queries">The step's view, synced at its start.</param>
    /// <param name="request">The step's filled prompt and what it says of its work.</param>
    public static ContextPack Make(CodebaseGraphQueries queries, ContextPackRequest request)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Prompt);
        ArgumentNullException.ThrowIfNull(request.MayRead);
        ArgumentNullException.ThrowIfNull(request.Writes);
        ArgumentOutOfRangeException.ThrowIfNegative(request.Tokens);

        return new Packing(queries, request with { MayRead = OncePerFile(request.MayRead) }).Make();
    }

    /// <summary>
    /// How near each node of <paramref name="queries"/>' view is to the work <paramref name="request"/> says, for the ties of
    /// <c>find</c>: nothing is read until a tie asks, and then the walk of the request's pack goes only as far as page 1 of it
    /// would hold - the view's names are weighed against the prompt's words only where what the work names, was given and
    /// writes does not fill that page - with no page kept.
    /// </summary>
    /// <param name="queries">The view, as the pack of the same work is made of.</param>
    /// <param name="request">The step's filled prompt and what it says of its work.</param>
    public static GraphNearness NearOf(CodebaseGraphQueries queries, ContextPackRequest request)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(request);

        return new GraphNearness(
            () => new Packing(queries, request with { MayRead = OncePerFile(request.MayRead) }).Reached(),
            request.Writes,
            request.Changes?.Files ?? [],
            Identifier().Matches(request.Prompt).Select(match => match.Value));
    }

    /// <summary>
    /// <paramref name="mayRead"/>, asked of each file once while one text is made, however many nodes and edges lead to it: an
    /// answer follows the file's links on the disk, and a graph holds hundreds of edges for each of its files.
    /// </summary>
    /// <param name="mayRead">Whether a file may be read, by its path relative to the tree.</param>
    internal static Func<string, bool> OncePerFile(Func<string, bool> mayRead)
    {
        var told = new Dictionary<string, bool>(StringComparer.Ordinal);

        return path => told.TryGetValue(path, out var may) ? may : told[path] = mayRead(path);
    }

    /// <summary>The weight an edge of <paramref name="confidence"/> carries a score by: <c>exact</c> 1, <c>unique</c> 0.7, <c>candidates</c> and <c>doubted</c> 0.3.</summary>
    /// <param name="confidence">One of <see cref="CodeConfidences.All"/>.</param>
    public static double Confidence(string confidence) => confidence switch
    {
        CodeConfidences.Exact => 1,
        CodeConfidences.Unique => 0.7,
        _ => 0.3,
    };

    /// <summary>
    /// How the node <paramref name="step"/> reaches stands to <paramref name="from"/>, the node it was reached from, as its
    /// line says it: <c>calls FoldAsync</c>, <c>tests FoldAsync</c>, <c>called by Run</c>.
    /// </summary>
    /// <param name="step">The edge followed.</param>
    /// <param name="from">The simple name of the node it was followed from.</param>
    public static string Phrase(GraphStep step, string from) => $"{Verb(step).Said} {from}";

    /// <summary>
    /// <see cref="Phrase"/> as a clause that follows the node named before it, as a path reads a step after its first:
    /// <c>which calls FoldAsync</c>, <c>which is overridden by Area</c>.
    /// </summary>
    /// <param name="step">The edge followed.</param>
    /// <param name="from">The name of the node it was followed from.</param>
    public static string Which(GraphStep step, string from)
    {
        var (said, passive) = Verb(step);
        return passive ? $"which is {said} {from}" : $"which {said} {from}";
    }

    /// <summary>
    /// How <see cref="Phrase"/> says the edge <paramref name="step"/> followed, and whether it says it of the node reached as
    /// what the edge's own node does to it - followed out of a node, all but a dispatch, which the member reached answers.
    /// </summary>
    private static (string Said, bool Passive) Verb(GraphStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        var said = (step.Kind, step.Side) switch
        {
            (CodeEdgeKinds.Calls, GraphSide.In) => "calls",
            (CodeEdgeKinds.Calls, GraphSide.Out) => "called by",
            (CodeEdgeKinds.Instantiates, GraphSide.In) => "makes",
            (CodeEdgeKinds.References, GraphSide.In) => "names",
            (CodeEdgeKinds.Measures, GraphSide.In) => "goes by the layout of",
            (CodeEdgeKinds.Inherits, GraphSide.Out) => "base of",
            (CodeEdgeKinds.Inherits, GraphSide.In) => "derives from",
            (CodeEdgeKinds.MixesIn, GraphSide.Out) => "mixed into",
            (CodeEdgeKinds.MixesIn, GraphSide.In) => "mixes in",
            (CodeEdgeKinds.Implements, GraphSide.Out) => "implemented by",
            (CodeEdgeKinds.Implements, GraphSide.In) => "implements",
            (CodeEdgeKinds.Overrides, GraphSide.Out) => "overridden by",
            (CodeEdgeKinds.Overrides, GraphSide.In) => "overrides",
            (CodeEdgeKinds.Dispatches, GraphSide.Out) => "answers",
            (CodeEdgeKinds.Dispatches, GraphSide.In) => "dispatches to",
            (CodeEdgeKinds.Tests, GraphSide.In) => "tests",
            (CodeEdgeKinds.Tests, GraphSide.Out) => "tested by",
            (CodeEdgeKinds.References, GraphSide.Out) => "named by",
            (CodeEdgeKinds.ProjectReference, GraphSide.In) => "references",
            (CodeEdgeKinds.ProjectReference, GraphSide.Out) => "referenced by",
            (CodeEdgeKinds.Contains, GraphSide.In) => "holds",
            (CodeEdgeKinds.Includes, GraphSide.In) => "takes in",
            (_, GraphSide.Out) => $"{step.Kind} of",
            _ => step.Kind,
        };

        return (said, step.Side == GraphSide.Out && step.Kind != CodeEdgeKinds.Dispatches);
    }

    /// <summary>
    /// How much of a node's score an edge carries on to a node it reaches, before the share of the neighbours of its kind:
    /// half, as one more step from the work; a change's tests carry it whole, so they lead its impact.
    /// </summary>
    private static double Carried(string kind, bool impact) => impact && string.Equals(kind, CodeEdgeKinds.Tests, StringComparison.Ordinal) ? 1 : 0.5;

    /// <summary>The making of one pack: its seeds, its walks, and its pages, laid once whole.</summary>
    private sealed class Packing(CodebaseGraphQueries queries, ContextPackRequest request)
    {
        private readonly HashSet<string> _refused = new(StringComparer.Ordinal);
        private readonly HashSet<string> _namedPaths = new(StringComparer.Ordinal);
        private readonly List<Seed> _seeds = [];
        private readonly Dictionary<string, Seed> _seeded = new(StringComparer.Ordinal);

        /// <summary>The nodes a line of the pack lists already: a later walk goes through each and never lists it again.</summary>
        private readonly HashSet<string> _listed = new(StringComparer.Ordinal);

        /// <summary>What each file a seed is told by declares, read once a path however many sites, homes and names ask of it; null where the view holds no such file.</summary>
        private readonly Dictionary<string, CodebaseGraphQueries.FileDeclarations?> _declarations = new(StringComparer.Ordinal);

        /// <summary>The caption the task's lines are under: none where the pack holds no change.</summary>
        private string? _taskCaption;

        public ContextPack Make()
        {
            Seeded();
            Worded();

            List<ContextPackSeed> seeds = [.. _seeded.Values.OrderBy(seed => seed.Order).Select(seed => new ContextPackSeed(seed.Id, seed.Why))];
            var page = Pages(worded: null);

            if (page?.Page(1) is not { } one)
            {
                return new ContextPack(string.Empty, seeds, [], [], 0, _refused.Count);
            }

            List<ContextPackLine> lines = [.. one.Lines.Where(line => !string.Equals(line.Caption, NotCompared, StringComparison.Ordinal)).Select(line => new ContextPackLine(line.Id, line.Text))];
            return new ContextPack(one.Text, seeds, one.Nodes, lines, one.Tokens, _refused.Count) { Paged = page };
        }

        /// <summary>What is nearest the work: the nodes page 1 of its pack lists and those of the working sets it was given - and the files its prompt names.</summary>
        public (IEnumerable<string> Ids, IEnumerable<string> Paths) Reached()
        {
            Seeded();

            var nodes = Pages(worded: Worded)?.Page(1)?.Nodes ?? [];

            return ([.. nodes, .. request.Worked.Select(worked => worked.Id)], _namedPaths);
        }

        /// <summary>
        /// The pack's pages, each laid as it is first asked, from this same view: a prompt's words match most of a large tree,
        /// whose pages hardly a step asks for, so no page says how many there are. Null where the request asks for no pack.
        /// </summary>
        /// <param name="worded">Gives the seeds of the prompt's words as the walk comes to them; null where they are seeded already.</param>
        private GraphTextPages? Pages(Func<IEnumerable<Seed>>? worded)
        {
            var changed = request.From == ContextPackFrom.Changes && request.Changes is { } read ? Changed(read) : null;
            var uncompared = Uncompared();
            var first = FirstLine(changed?.Lines.Count ?? 0, uncompared.Count);

            _taskCaption = changed is { Lines.Count: > 0 } ? "the task:" : null;

            return request.Tokens == 0 ? null : GraphTextPages.AsAsked(Lines(uncompared, changed, worded), request.Tokens, number => number == 1 ? first : $"codebase graph: context pack page {Number(number)}", Last, ByFile);
        }

        /// <summary>
        /// Every line of the pack, in the order its pages give them, read as far as its pages are asked: each changed file that
        /// could not be compared and each doubt of which changed, then the declarations the work changed, then their impact
        /// set best first, then what the task gives best first - each node listed once, by the first that reaches it.
        /// </summary>
        private IEnumerable<GraphTextLine> Lines(IReadOnlyList<CodeUncomparedFile> uncompared, (List<Entry> Lines, List<GraphCard> Held)? changed, Func<IEnumerable<Seed>>? worded)
        {
            foreach (var file in uncompared)
            {
                yield return new GraphTextLine(NotCompared, $"{ReportText.Printable(file.Path)} ({TextLines.OneLine(file.Why)})");
            }

            foreach (var doubt in request.Changes?.Doubts ?? [])
            {
                yield return new GraphTextLine(NotCompared, $"any file ({TextLines.OneLine(doubt)})");
            }

            if (changed is { Lines.Count: > 0 } change)
            {
                foreach (var entry in change.Lines)
                {
                    yield return new GraphTextLine("changed:", entry.Line, entry.Id);
                }

                // Their impact set is walked twice, the same walk each time: the tests it reaches first, under a section of
                // their own, however each came to be reached - one that makes a changed type stands there too -, then every other node it reaches.
                IEnumerable<GraphWalked> Impacts() => Impact(queries, change.Held.Select((card, order) => new GraphWalked(card.Id, EditedWeight, order, 0) { Why = "changed" }), Reads);

                foreach (var line in Section("their tests:", Impacts().Where(reach => reach.By is not null && queries.IsTest(reach.Id))))
                {
                    yield return line;
                }

                foreach (var line in Section("their impact:", Impacts().Where(reach => reach.By is not null && !queries.IsTest(reach.Id))))
                {
                    yield return line;
                }
            }

            static GraphWalked From(Seed seed) => new(seed.Id, seed.Weight, seed.Order, 0) { Why = seed.Why };

            foreach (var line in Section(_taskCaption, BestFirst(queries, _seeds.Select(From), Walked, impact: false, Reads, worded is null ? null : () => worded().Select(From))))
            {
                yield return line;
            }
        }

        /// <summary>
        /// One section's lines from a walk best first: each node it reaches that no line listed yet, in the order the walk
        /// reaches it, generated code after every other - held back until the walk has given the rest - and never one that stands in no file, for
        /// a pack says what to read (<see cref="CodebaseGraphQueries.IsWritten"/>).
        /// </summary>
        private IEnumerable<GraphTextLine> Section(string? caption, IEnumerable<GraphWalked> walk)
        {
            var generated = new List<GraphTextLine>();

            foreach (var reach in walk)
            {
                if (!queries.IsWritten(reach.Id) || !_listed.Add(reach.Id))
                {
                    continue;
                }

                var card = queries.Card(reach.Id);
                var from = reach.By is null ? null : queries.Card(reach.From!);
                var relation = reach.By is { } by ? Related(Phrase(by, from!.Name), by.Confidence) : reach.Why!;
                var line = new GraphTextLine(caption, $"{GraphLines.Of(CountedBy(card, reach.By, from))} | {relation}", card.Id);

                if (card.Generated)
                {
                    generated.Add(line);
                    continue;
                }

                yield return line;
            }

            foreach (var line in generated)
            {
                yield return line;
            }
        }

        /// <summary>
        /// <paramref name="card"/> as its line says it. A member reached from one it answers, whose own line the pack lists, is
        /// said without its callers where they are that member's and it calls nothing: its line says it answers it, and the line
        /// of the nearest member up that chain of answers whose line says its callers counts them - the member one it answers
        /// answers in turn, and so on up; one with a caller of its own says its callers, those of the one it answers among them -
        /// so an interface of many implementations, or a member overridden again and again, has its callers counted once, never
        /// on the line of each. Every caller of a member is one of each that answers it, so as many are the same ones. A caller
        /// of its own, or a callee, has both said.
        /// </summary>
        /// <param name="card">The node.</param>
        /// <param name="by">The edge the walk reached it by; null for a seed.</param>
        /// <param name="from">The node the walk reached it from; null for a seed.</param>
        private GraphCard CountedBy(GraphCard card, GraphStep? by, GraphCard? from)
            => by is not null && from is not null && GraphRelations.ReachesAnswering((by.Side, by.Kind)) && _listed.Contains(from.Id)
                && card.Callees == 0 && card.Callers == from.Callers
                ? card with { Callers = 0 }
                : card;

        /// <summary>
        /// The seeds the walk takes first, in its order: what the prompt names, the classes' sites and homes, the working sets
        /// and the files the step writes. Those of the prompt's words come after them (<see cref="Worded"/>).
        /// </summary>
        private void Seeded()
        {
            foreach (var (card, weight, why, kind) in Named())
            {
                Seed(card.Id, card.Path, weight, why, kind);
            }

            foreach (var closure in request.Closure)
            {
                foreach (var (card, weight, why) in AtSite(closure))
                {
                    Seed(card.Id, card.Path, weight, why, SeedKind.Closure);
                }
            }

            foreach (var worked in request.Worked.Where(one => queries.Holds(one.Id)))
            {
                // Weighed by use: each touch past the first adds a part of what is left of one, never a whole one, so an
                // edited node stays above every node that was not.
                var weight = (worked.Edited ? EditedWeight : NamedWeight) + 1 - (1.0 / Math.Max(1, worked.Uses));
                Seed(worked.Id, queries.CardPathOf(worked.Id), weight, worked.Edited ? "edited before" : "used before", SeedKind.Worked);
            }

            foreach (var path in queries.Paths.Where(request.Writes).Order(StringComparer.Ordinal))
            {
                foreach (var id in queries.OutlinedIn(path, CodeNodeKinds.Declarations))
                {
                    Seed(id, path, WrittenWeight, "in a file the step writes", SeedKind.Written);
                }
            }
        }

        /// <summary>
        /// Seeds every node the prompt's words match, after every other seed, each weighed by its score's part of the best's -
        /// <see cref="WordWeight"/> at most -, and gives those: every name of the view is weighed for it.
        /// </summary>
        private IReadOnlyList<Seed> Worded()
        {
            var before = _seeds.Count;

            if (!string.IsNullOrWhiteSpace(request.Prompt))
            {
                var matched = queries.Scored(request.Prompt).Where(scored => CodeNodeKinds.Declarations.Contains(scored.Named.Kind, StringComparer.Ordinal) && Reads(scored.Named.Id, scored.Named.Path)).ToList();
                var best = matched.Count == 0 ? 0 : matched.Max(scored => scored.Score);

                foreach (var (named, score) in matched)
                {
                    Seed(named.Id, named.Path, WordWeight * score / best, "matches the task", SeedKind.Words);
                }
            }

            return _seeds[before..];
        }

        /// <summary>
        /// A seed, where the step may read its node and no seed of it before weighs as much; the node is recorded by its
        /// heaviest seed, the first of equals - the one its own line is reached by.
        /// </summary>
        private void Seed(string id, string path, double weight, string why, SeedKind kind)
        {
            if (!Reads(id, path) || (_seeded.TryGetValue(id, out var had) && had.Weight >= weight))
            {
                return;
            }

            var seed = new Seed(id, weight, why, _seeds.Count, kind);
            _seeds.Add(seed);
            _seeded[id] = seed;
        }

        /// <summary>
        /// What the prompt names exactly, in the order it names them: each backquoted symbol or path, each
        /// <c>path:line</c> (a stack frame's and a compiler's among them), each qualified name and each handle the view holds.
        /// A name several nodes the step may read carry seeds every one of them, however many, sharing the weight of a
        /// name written (<see cref="WrittenWeight"/>) among them, each its part of it; a file seeds its declarations.
        /// </summary>
        private IEnumerable<(GraphCard Card, double Weight, string Why, SeedKind Kind)> Named()
        {
            var said = new List<(int At, string Text, bool Quoted)>();
            var quoted = new List<(int Start, int End)>();

            foreach (Match match in Quoted().Matches(request.Prompt))
            {
                said.Add((match.Index, match.Groups["text"].Value.Trim(), true));
                quoted.Add((match.Index, match.Index + match.Length));
            }

            bool InQuotes(int at) => quoted.Any(span => at >= span.Start && at < span.End);

            foreach (Match match in AtLines().SelectMany(pattern => pattern.Matches(request.Prompt)).Where(match => !InQuotes(match.Index)))
            {
                said.Add((match.Index, match.Value, false));
            }

            foreach (var (at, name) in QualifiedNames(request.Prompt).Where(name => !InQuotes(name.At)))
            {
                said.Add((at, name, false));
            }

            foreach (var (at, handle) in Handles(request.Prompt).Where(handle => !InQuotes(handle.At)))
            {
                if (queries.Resolve(handle) is GraphResolve.Found found && found.Card.Handle == handle)
                {
                    said.Add((at, handle, false));
                }
            }

            foreach (var (_, text, isQuoted) in said.OrderBy(one => one.At))
            {
                foreach (var seed in Resolved(text, isQuoted))
                {
                    yield return seed;
                }
            }
        }

        private IEnumerable<(GraphCard Card, double Weight, string Why, SeedKind Kind)> Resolved(string text, bool quoted)
        {
            if (text.Length == 0)
            {
                return [];
            }

            if (AtLines().Select(pattern => pattern.Match(text)).FirstOrDefault(match => match.Success && match.Length == text.Length) is { } atLine)
            {
                if (Relative(atLine.Groups["path"].Value) is not { } path || !int.TryParse(atLine.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line))
                {
                    return [];
                }

                _namedPaths.Add(path);
                return queries.AtLine(path, line) is { } card ? [(card, NamedWeight, "named", SeedKind.Named)] : [];
            }

            if (!quoted)
            {
                return queries.Resolve(text) is GraphResolve.Found found ? [(found.Card, NamedWeight, "named", SeedKind.Named)] : [];
            }

            var name = CodebaseGraphQueries.SymbolNamed(text);

            if (Relative(name) is { } file)
            {
                _namedPaths.Add(file);
                return [.. Declarations(file).Select(card => (card, FileWeight, "in a file named", SeedKind.File))];
            }

            return queries.Resolve(name) switch
            {
                GraphResolve.Found found => [(found.Card, NamedWeight, "named", SeedKind.Named)],
                GraphResolve.Candidates candidates when candidates.Cards.Where(Reads).ToList() is { Count: > 0 } read
                    => [.. read.Select(card => (card, WrittenWeight / read.Count, $"one of {Number(read.Count)} named '{name}'", SeedKind.Named))],
                _ => [],
            };
        }

        /// <summary>
        /// The seeds of one site or home of a class the item closes: the declaration the site's symbol names in the
        /// site's file, at the weight of a named symbol - each of them, where the name is one several of the file's
        /// declarations carry - and, where the site names no symbol or nothing in the file carries it, the file's
        /// declarations as a file the prompt names, at a named file's weight. The site's path and its symbol are read by
        /// the rules of what a prompt names - the path the view holds it at, with either separator, a leading
        /// <c>./</c> or an ending of it (<see cref="Relative"/>), and the symbol by the one owner of which declarations of a
        /// file a written symbol names (<see cref="CodebaseGraphQueries.FileDeclarations.Named"/>) - so a site the plan check
        /// accepts seeds what the prompt's own name of it would. The file's declarations are read once a path, however many
        /// sites and homes name it (<see cref="DeclarationsAt"/>). Nothing where the view holds no such file.
        /// </summary>
        private IEnumerable<(GraphCard Card, double Weight, string Why)> AtSite(ContextPackClosure closure)
        {
            if (Relative(closure.Path) is not { } path)
            {
                return [];
            }

            var why = closure.Home ? "the home of a class the item closes" : "a site of a class the item closes";

            return DeclarationsAt(path) is not { } declared ? []
                : declared.Named(closure.Symbol ?? string.Empty) is { Count: > 0 } named ? named.Select(card => (card, NamedWeight, why))
                : declared.Cards.Select(card => (card, FileWeight, "in a file a class of the item names"));
        }

        /// <summary>
        /// The path the view holds that <paramref name="written"/> names, with either separator: relative to the tree, the
        /// longest of its endings the view holds - one under the tree, or a stack frame's or a compiler's from another
        /// machine or checkout - or the one file the view holds that ends with it - a compiler's path relative to its
        /// project; null where it holds none, or several end with it.
        /// </summary>
        private string? Relative(string written)
        {
            if (queries.HeldPath(written) is { } held)
            {
                return held;
            }

            var parts = CodeGraphIds.Slashed(written).Split('/');

            if (Enumerable.Range(1, Math.Max(0, parts.Length - 1)).Select(at => queries.HeldPath(string.Join('/', parts[at..]))).FirstOrDefault(found => found is not null) is { } ending)
            {
                return ending;
            }

            var tail = "/" + string.Join('/', parts.Where(part => part.Length > 0));
            return tail.Length > 1 && queries.Paths.Where(path => path.EndsWith(tail, StringComparison.Ordinal)).Take(2).ToList() is [var only] ? only : null;
        }

        /// <summary>The declarations of the file at <paramref name="path"/> a seed is told by: its types, members and sections.</summary>
        private IReadOnlyList<GraphCard> Declarations(string path) => DeclarationsAt(path)?.Cards ?? [];

        /// <summary>What the file at <paramref name="path"/> declares, asked of the view once a path (<see cref="CodebaseGraphQueries.DeclarationsOf"/>); null where it holds no such file.</summary>
        private CodebaseGraphQueries.FileDeclarations? DeclarationsAt(string path)
        {
            if (!_declarations.TryGetValue(path, out var declared))
            {
                _declarations[path] = declared = queries.DeclarationsOf(path);
            }

            return declared;
        }

        /// <summary>
        /// The declarations changed the step may read - each with where its lines differ, one moved between files said so,
        /// and those taken out as the base held them, what went with its container said by the container - generated code
        /// after every other, and the cards of those the view holds, which the impact set is walked from; null where no
        /// change the step may read was found.
        /// </summary>
        private (List<Entry> Lines, List<GraphCard> Held)? Changed(CodebaseGraphChanges changes)
        {
            var changed = new List<Entry>();
            var held = new List<GraphCard>();
            var parts = new HashSet<(string Id, string Path)>();
            var removed = changes.Nodes.Where(node => node.Change == CodeChanges.Removed).ToList();
            var gone = removed.ToLookup(node => node.Id, StringComparer.Ordinal);
            var movedFrom = new HashSet<CodeChangedNode>(ReferenceEqualityComparer.Instance);

            foreach (var node in changes.Nodes.Where(node => node.Change != CodeChanges.Removed).OrderBy(node => node.Path, StringComparer.Ordinal).ThenBy(node => node.Start))
            {
                // A part of a node spread over files is listed for each file it changed in.
                if (!queries.Holds(node.Id) || queries.Part(node.Id, node.Path) is not { } card || !Reads(card) || !parts.Add((node.Id, node.Path)))
                {
                    continue;
                }

                if (_listed.Add(card.Id))
                {
                    held.Add(card);
                }

                // A declaration added where the base held it in another file the step may read moved from there.
                var moved = node.Change == CodeChanges.Added ? gone[node.Id].FirstOrDefault(was => was.Path != node.Path && request.MayRead(was.Path) && !movedFrom.Contains(was)) : null;
                var said = moved is not null ? changes.Base is null ? $"moved from {moved.Path}" : $"moved from {moved.Path}:{Number(moved.Start)}-{Number(moved.End)}"
                    : node.Change == CodeChanges.Added ? "added"
                    : Where(node.Lines);

                if (moved is not null)
                {
                    movedFrom.Add(moved);
                }

                changed.Add(new Entry(card.Id, $"{GraphLines.Of(card)} | {said}", card.Generated));
            }

            // Each declaration taken out and not said moved, as the base held it - one taken out with what it was declared
            // inside said by that alone - whether or not another file still declares a part of it.
            var told = removed.Where(node => !movedFrom.Contains(node)).Select(node => (node.Id, node.Path)).ToHashSet();

            foreach (var node in removed.Where(node => !movedFrom.Contains(node) && (node.Parent is not { } parent || !told.Contains((parent, node.Path)))).OrderBy(node => node.Path, StringComparer.Ordinal).ThenBy(node => node.Start))
            {
                if (!request.MayRead(node.Path))
                {
                    _refused.Add(node.Id);
                    continue;
                }

                // A work item's own change is told from no one commit, so no lines of one say where it was.
                var was = changes.Base is { } against ? $"was {node.Path}:{Number(node.Start)}-{Number(node.End)} at {ReportText.Commit(against)}" : $"was in {node.Path}";

                changed.Add(new Entry(null, $"removed {node.Kind} {node.Qualified} | {was}", false));
            }

            return changed.Count == 0 ? null : ([.. changed.OrderBy(entry => entry.Generated ? 1 : 0)], held);
        }

        /// <summary>The differing files the step may read that could not be compared, with why: each a line of its own, ahead of what the pack lists.</summary>
        private List<CodeUncomparedFile> Uncompared() => [.. request.Changes?.Uncompared.Where(file => request.MayRead(file.Path)) ?? []];

        /// <summary>A node's relation as its line says it: the edge's confidence where it is not exact.</summary>
        private static string Related(string relation, string confidence)
            => string.Equals(confidence, CodeConfidences.Exact, StringComparison.Ordinal) ? relation : $"{relation} | {confidence}";

        /// <summary>
        /// A page's lines as the page writes them: those of the task by file - each file where its best node on the page
        /// stands, its nodes by line - and every other in the order it was reached.
        /// </summary>
        private IReadOnlyList<GraphTextLine> ByFile(IReadOnlyList<GraphTextLine> page)
        {
            var task = page.Where(line => line.Id is not null && string.Equals(line.Caption, _taskCaption, StringComparison.Ordinal)).ToList();

            if (task.Count == 0)
            {
                return page;
            }

            var files = task.Select(line => queries.Card(line.Id!).Path).Distinct(StringComparer.Ordinal).ToList();
            var arranged = task
                .OrderBy(line => files.IndexOf(queries.Card(line.Id!).Path))
                .ThenBy(line => queries.Card(line.Id!).Start)
                .ThenBy(line => line.Id, StringComparer.Ordinal)
                .ToList();

            return [.. page.Where(line => !task.Contains(line)), .. arranged];
        }

        /// <summary>
        /// The pack's first line: the view, its commit, how many files the step may read the tree holds otherwise than its
        /// base - or its work item changed itself - and how many of them could not be compared, with every doubt of which
        /// files changed - each listed after it, with why - and what the pack was seeded from - or, under change-first, how
        /// many lines the changes lead with, or why the task's seeds stand in for them: never that nothing, or no
        /// declaration, changed while a file was not compared or a doubt stands, for what changed is not known.
        /// </summary>
        private string FirstLine(int changesLead, int uncompared)
        {
            var line = new System.Text.StringBuilder($"codebase graph: view '{queries.View}' at {(queries.Head is { } head ? ReportText.Commit(head) : "no commit")}");
            var own = request.Changes is { Base: null };
            var doubts = request.Changes?.Doubts.Count ?? 0;

            if (request.Changes is { } read)
            {
                var files = ReportText.Counted(read.Files.Count(request.MayRead), "file");

                line.Append(read.Base is { } against ? $", {files} differing from its base {ReportText.Commit(against)}" : $", {files} its work item changed itself");
            }

            line.Append("; ");

            // Every changed file not compared, or a doubt of which files did, leaves nothing to say of the rest: the task's
            // seeds stand in, said as following from it.
            var restUntold = doubts > 0 || (uncompared > 0 && uncompared == request.Changes!.Files.Count(request.MayRead));

            if (uncompared + doubts > 0)
            {
                string[] untold =
                [
                    .. uncompared > 0 ? [$"{ReportText.Counted(uncompared, own ? "changed file" : "differing file")} could not be compared"] : Array.Empty<string>(),
                    .. doubts > 0 ? [$"{ReportText.Counted(doubts, "doubt")} of what it changed"] : Array.Empty<string>(),
                ];

                line.Append(CultureInfo.InvariantCulture, $"{ReportText.Listed(untold, "and")}, each listed under '{NotCompared}'");
                line.Append(request.From == ContextPackFrom.Changes && changesLead == 0 && restUntold ? ", " : "; ");
            }

            if (request.From == ContextPackFrom.Changes)
            {
                line.Append(changesLead > 0 ? $"packed from those changes first - {ReportText.Counted(changesLead, "declaration")} added, changed or taken out, their tests, then their impact - then from the task: "
                    : request.ChangesUnread is { } why ? $"its changes could not be read ({TextLines.OneLine(why).TrimEnd('.')}), so packed from the task: "
                    : request.Changes is null ? "no base to compare with, so packed from the task: "
                    : restUntold ? "so packed from the task: "
                    : uncompared > 0 ? own ? "this view holds no declaration it changed in the rest, so packed from the task: " : "no declaration among the rest changed, so packed from the task: "
                    : request.Changes.Files.Any(request.MayRead) ? own ? "this view holds no declaration it changed in them, so packed from the task: " : "no declaration among them changed, so packed from the task: "
                    : own ? "it changed nothing, so packed from the task: "
                    : "no change against its base, so packed from the task: ");
            }
            else
            {
                line.Append("packed from the task: ");
            }

            var parts = _seeded.Values.GroupBy(seed => seed.Kind).OrderBy(group => group.Key)
                .Select(group => Said(group.Key, group.Count()))
                .ToList();

            line.Append(parts.Count == 0 ? "nothing in it names or matches a node the view holds - ask the graph tool" : string.Join(", ", parts));

            // What a tool lacked is said once, here: no line of the pack leads to or from what is not bound.
            if (queries.NotBound.Lacks(request.MayRead) is { Count: > 0 } lacks)
            {
                line.Append(CultureInfo.InvariantCulture, $"; {ReportText.Listed(lacks, "and")} bound to nothing here, so no line says what that code names");
            }

            return line.ToString();
        }

        private static string Said(SeedKind kind, int count) => kind switch
        {
            SeedKind.Named => ReportText.Counted(count, "node") + " it names",
            SeedKind.Closure => ReportText.Counted(count, "declaration") + " at the sites and homes of the classes it is to close",
            SeedKind.File => ReportText.Counted(count, "declaration") + " of the files it names",
            SeedKind.Worked => ReportText.Counted(count, "working set node"),
            SeedKind.Written => ReportText.Counted(count, "declaration") + " of the files the step writes",
            _ => ReportText.Counted(count, "node") + " its words match",
        };

        /// <summary>
        /// A page's last line: how many nodes it lists and its tokens of the page's size, and where the pack goes on - nothing
        /// left out where it is one page; else which page it is, that more follows and how to ask for the next, or that it is
        /// the last - and how many nodes the read rule left out of the walk so far, of the whole walk on the last.
        /// </summary>
        private string Last(GraphTextPageEnd end)
        {
            var nodes = end.Nodes.Count;
            var of = $"context pack page {Number(end.Page)}";
            var where = end is { Last: true, Page: 1 } ? "nothing left out"
                : end.Last ? $"{of} · the last"
                : request.Asks ? $"{of} · more follows: ask graph for pack with page: {Number(end.Page + 1)} for the next"
                : $"{of} · more follows on the pages after it, which a step whose graph is tools asks the graph for";
            var line = $"{ReportText.Counted(nodes, "node")}, ~{Number(end.Tokens)} of {Number(request.Tokens)} tokens; {where}";

            return _refused.Count == 0 ? line : $"{line}; {Number(_refused.Count)} in files the step may not read left out{(end.Last ? string.Empty : " so far")}";
        }

        /// <summary>Whether the step may read <paramref name="card"/>'s file, a node it may not counted as left out.</summary>
        private bool Reads(GraphCard card) => Reads(card.Id, card.Path);

        /// <summary>Whether the step may read the file of the node <paramref name="id"/>, a node it may not counted as left out.</summary>
        private bool Reads(string id) => Reads(id, queries.CardPathOf(id));

        private bool Reads(string id, string path)
        {
            if (request.MayRead(path))
            {
                return true;
            }

            _refused.Add(id);
            return false;
        }

        private static string Where(IReadOnlyList<CodeLineHunk> hunks)
        {
            var changed = hunks.Where(hunk => hunk.Count > 0).Select(hunk => hunk.Count == 1 ? Number(hunk.Start) : $"{Number(hunk.Start)}-{Number(hunk.End)}").ToList();
            var taken = hunks.Where(hunk => hunk.Count == 0).Select(hunk => Number(hunk.Start - 1)).ToList();
            var said = new List<string>();

            if (changed.Count > 0)
            {
                said.Add($"changed at {string.Join(", ", changed)}");
            }

            if (taken.Count > 0)
            {
                said.Add($"lines taken out after {string.Join(", ", taken)}");
            }

            return said.Count == 0 ? "changed" : string.Join("; ", said);
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Each qualified name <paramref name="prompt"/> holds, with where it begins: dotted or <c>::</c>-joined parts, each a
    /// letter or underscore then word characters, at a place no word character, dot, colon or separator stands before, and
    /// ending where no word character or separator follows - its last parts given up, at a dot, where one does, as a
    /// name that runs into a path is read only up to the path.
    /// </summary>
    private static IEnumerable<(int At, string Name)> QualifiedNames(string prompt)
    {
        foreach (Match match in QualifiedName().Matches(prompt))
        {
            if (match.Index > 0 && (char.IsLetterOrDigit(prompt[match.Index - 1]) || prompt[match.Index - 1] is '_' or '.' or ':' or '\\' or '/'))
            {
                continue;
            }

            var end = match.Index + match.Length;

            if (end < prompt.Length && (char.IsLetterOrDigit(prompt[end]) || prompt[end] is '_' or '/' or '\\'))
            {
                // The name runs into a path: given up to the end of its part before the last, where it has two parts left.
                var name = match.Value;
                var separator = Math.Max(name.LastIndexOf('.'), name.LastIndexOf("::", StringComparison.Ordinal));
                var kept = separator > 0 ? name[..separator] : string.Empty;

                if (kept.Contains('.', StringComparison.Ordinal) || kept.Contains("::", StringComparison.Ordinal))
                {
                    yield return (match.Index, kept);
                }

                continue;
            }

            yield return (match.Index, match.Value);
        }
    }

    /// <summary>
    /// Each handle <paramref name="prompt"/> holds, with where it begins: the first <see cref="CodeGraphIds.HandleLength"/>
    /// or more characters of a digest, as its owner's pattern finds them (<see cref="FileContentHash.PrefixPattern"/>, at
    /// most a whole digest), whole - no word character or dash beside it, so a longer run of the digest's digits is no
    /// handle.
    /// </summary>
    private static IEnumerable<(int At, string Handle)> Handles(string prompt)
    {
        foreach (Match match in HexRun().Matches(prompt))
        {
            var end = match.Index + match.Length;

            if (match.Length >= CodeGraphIds.HandleLength
                && (match.Index == 0 || !(char.IsLetterOrDigit(prompt[match.Index - 1]) || prompt[match.Index - 1] is '_' or '-'))
                && (end == prompt.Length || !(char.IsLetterOrDigit(prompt[end]) || prompt[end] is '_' or '-')))
            {
                yield return (match.Index, match.Value);
            }
        }
    }

    /// <summary>A seed: a node, its weight, why it is one, where it stands among the seeds, and what kind of seed it is.</summary>
    private sealed record Seed(string Id, double Weight, string Why, int Order, SeedKind Kind);

    /// <summary>What made a node a seed, in the order the first line says them.</summary>
    private enum SeedKind
    {
        Named,
        Closure,
        File,
        Worked,
        Written,
        Words,
    }

    /// <summary>The order a walk settles what it reached in: the better score first, then the earlier source, the fewer edges, the id.</summary>
    private sealed class ReachOrder : IComparer<GraphWalked>
    {
        public static ReachOrder Instance { get; } = new();

        public int Compare(GraphWalked? x, GraphWalked? y)
        {
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(y);

            return x.Score != y.Score ? y.Score.CompareTo(x.Score)
                : x.Order != y.Order ? x.Order.CompareTo(y.Order)
                : x.Hop != y.Hop ? x.Hop.CompareTo(y.Hop)
                : string.CompareOrdinal(x.Id, y.Id);
        }
    }

    /// <summary>One changed line of the pack: the node it names, where it names one, and whether it is generated code.</summary>
    private sealed record Entry(string? Id, string Line, bool Generated);

    private static Regex Quoted() => QuotedPattern.Value;

    /// <summary>
    /// The three spellings of a file and a line in it - a stack frame's <c>:line n</c>, a range's <c>:n</c> and a
    /// compiler's <c>(n,c)</c> - each a pattern of its own over <see cref="AtLinePath"/>: the linear engine reads the
    /// three as one alternation only in part, losing a match before the last where a path-shaped word precedes them,
    /// while each alone it reads as the backtracking engine does.
    /// </summary>
    private static IEnumerable<Regex> AtLines() => [AtLineWordPattern.Value, AtLineNumberedPattern.Value, AtLineParenPattern.Value];

    /// <summary>A file's path: a drive's root and any name and separator, ending in a name with a dot and an extension.</summary>
    private const string AtLinePath = @"(?<path>(?:[A-Za-z]:[\\/])?[\w.\-/\\]*\w\.\w+)";

    private static readonly Lazy<Regex> QuotedPattern = new(() => LinearRegex.Compile(@"`(?<text>[^`\r\n]+)`"));

    private static readonly Lazy<Regex> AtLineWordPattern = new(() => LinearRegex.Compile(AtLinePath + @":line (?<line>\d+)"));

    private static readonly Lazy<Regex> AtLineNumberedPattern = new(() => LinearRegex.Compile(AtLinePath + @":(?<line>\d+)(?:-\d+)?"));

    private static readonly Lazy<Regex> AtLineParenPattern = new(() => LinearRegex.Compile(AtLinePath + @"\((?<line>\d+)(?:,\d+)?\)"));

    private static Regex QualifiedName() => QualifiedPattern.Value;

    private static Regex HexRun() => HexPattern.Value;

    private static Regex Identifier() => IdentifierPattern.Value;

    private static readonly Lazy<Regex> QualifiedPattern = new(() => LinearRegex.Compile(@"[A-Za-z_]\w*(?:(?:\.|::)[A-Za-z_]\w*)+"));

    private static readonly Lazy<Regex> HexPattern = new(() => LinearRegex.Compile(FileContentHash.PrefixPattern));

    private static readonly Lazy<Regex> IdentifierPattern = new(() => LinearRegex.Compile(@"[A-Za-z_]\w*"));
}
