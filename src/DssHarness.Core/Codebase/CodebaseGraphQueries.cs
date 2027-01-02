using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The lookups a <see cref="CodebaseGraphRead"/> is asked by, indexed once from it: each node by its id, handle, qualified
/// and simple name and the line it is on, each file's nodes, each node's edges in and out by kind, and the words its names
/// split into weighed by how rare they are. One owner of what the <c>graph</c>
/// tool and the <c>query-codebase-graph</c> verb answer from - the same view and query answer alike - over the neutral model,
/// no language of its own. Disposing it lets go of its read's hold of the graph (<see cref="CodebaseGraphRead.Dispose"/>):
/// whoever owns the read disposes either.
/// </summary>
public sealed partial class CodebaseGraphQueries : IDisposable
{
    /// <summary>What a card counts as its callers, and as its callees: the nodes the view holds one call reaches, each once.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> CallersOnly = GraphRelations.Edges(GraphRelations.Callers);

    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> CalleesOnly = GraphRelations.Edges(GraphRelations.Callees);

    private readonly CodebaseGraphRead _read;

    /// <summary>What every question of a node, an edge or a file is looked up by (<see cref="IGraphLookups"/>).</summary>
    private readonly IGraphLookups _held;
    private readonly ConcurrentDictionary<string, GraphCard> _cards = new(StringComparer.Ordinal);

    /// <summary>
    /// The distinct nodes the view holds on each side of each set of candidates a card's counts went through - what names it,
    /// and its members - by the set's id and the side: gathered once a view, however many cards count through it.
    /// </summary>
    private readonly ConcurrentDictionary<(string Set, GraphSide Side, string Kind), SetEnds> _setEnds = new();

    /// <summary>What reaches a member a card's node answers by the edges a card counts through it (<see cref="AnsweredEndsOf"/>), gathered once a view.</summary>
    private readonly ConcurrentDictionary<(string Member, string Edges), SetEnds> _answeredEnds = new();

    /// <summary>What each member answers one edge away (<see cref="AnswersOf"/>), gathered once a view.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<GraphStep>> _answers = new(StringComparer.Ordinal);

    /// <summary>Which of those sets hold a file, by its names: made once, where a walk first asks.</summary>
    private readonly Lazy<CodeFileSets> _holding;

    /// <summary>The edges into each of those sets by their kind, so those of one are found among any number of another: made once, where a walk first asks.</summary>
    private readonly Lazy<ILookup<(string Set, string Kind), CodeEdge>> _intoSets;

    /// <summary>
    /// The files the view holds by what each is seen as: made once, where the files of a set are first asked for of a view
    /// that keeps no join (<see cref="FilesOf"/>).
    /// </summary>
    private readonly Lazy<CodeFilesSeen> _seen;

    /// <summary>Every path the view holds, by its spelling in any case: made once, where a file system that finds a name in any case first asks.</summary>
    private readonly Lazy<ILookup<string, string>> _folded;

    /// <summary>Lets go of the read's hold of the graph, once however often either is disposed.</summary>
    public void Dispose() => _read.Dispose();

    /// <inheritdoc cref="CodebaseGraphRead.Hold"/>
    internal IDisposable? Hold() => _read.Hold();

    /// <summary>Answers from <paramref name="read"/>, by its lookups on the disk where it has them (<see cref="CodebaseGraphRead.Kept"/>), else by those this process makes of it.</summary>
    /// <param name="read">The view to answer from, as a sync or a check or the read-only open left it.</param>
    public CodebaseGraphQueries(CodebaseGraphRead read)
        : this(read, LookupsOf(read))
    {
    }

    /// <summary>The lookups of <paramref name="read"/>: those on the disk where the graph keeps them of it, else made here.</summary>
    private static IGraphLookups LookupsOf(CodebaseGraphRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return read.Kept is { } kept ? new GraphLookupsFile(kept, read.Extract, () => new GraphLookupsHeld(read), why => read.KeptUnread(kept, why), read.MayRead) : new GraphLookupsHeld(read);
    }

    /// <summary>Answers from <paramref name="read"/> by <paramref name="lookups"/> of it.</summary>
    /// <param name="read">The view to answer from.</param>
    /// <param name="lookups">What each of its nodes, edges and files is looked up by.</param>
    internal CodebaseGraphQueries(CodebaseGraphRead read, IGraphLookups lookups)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(lookups);

        _read = read;
        _held = lookups;
        _graph = new(() => GraphOf(read, lookups));
        _folded = new(() => read.Files.Keys.ToLookup(key => key, StringComparer.OrdinalIgnoreCase));
        _holding = new(() => new CodeFileSets(_held.Sets.Select(symbol => symbol.Set!)));
        _seen = new(() => new CodeFilesSeen(_read.Files.Keys.Where(path => Holds(CodeGraphIds.FileId(path))).Select(path => (path, NamesOf(path)))));
        _affecting = new(() => new CodebaseAffectedIndex(this));
        _notBound = new(() => new CodebaseGraphNotBound(this));
        _generatedTypes = new(() =>
        {
            var types = Work.Each(_held.Answering(GraphFileAnswers.OwnCode))
                .SelectMany(path => (_held.Extract(path)?.Built?.Types ?? []).Select(type => (Type: type, Path: path)))
                .Where(type => _held.GeneratedOf(type.Type.Id) is not null)
                .GroupBy(type => type.Type.Id, StringComparer.Ordinal)
                .ToDictionary(alike => alike.Key, alike => alike.OrderBy(type => type.Path, StringComparer.Ordinal).First(), StringComparer.Ordinal);

            return (types, types.OrderBy(type => type.Key, StringComparer.Ordinal).ToLookup(type => type.Value.Path, type => type.Key, StringComparer.Ordinal));
        });
        _projects = new(() => _held.OfKind(CodeNodeKinds.Project)
            .Select(id => Card(id).Path)
            .Distinct(StringComparer.Ordinal)
            .GroupBy(CodeGraphIds.DirectoryOf, StringComparer.Ordinal)
            .ToDictionary(directory => directory.Key, directory => (IReadOnlyList<string>)[.. directory.Order(StringComparer.Ordinal)], StringComparer.Ordinal));
        _intoSets = new(() => _held.Sets.SelectMany(set => _held.In(set.Id)).ToLookup(edge => (edge.To, edge.Kind)));
    }

    /// <summary>
    /// The node <paramref name="id"/> and every other part of its declaration: what the walks that read members - the
    /// <c>node</c> operation, a <c>related</c> walk, a type's outline, the spans a body is served from - walk as one.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    public IReadOnlyList<string> OneDeclaration(string id)
        => _held.OtherParts(id) is { Count: > 0 } parts ? [id, .. parts] : [id];

    /// <summary>The view answered from: <c>base</c>, or an agent's name.</summary>
    public string View => _read.View;

    /// <summary>The commit the tree's HEAD named when it was listed, where it named one.</summary>
    public string? Head => _read.Head;

    /// <summary>
    /// The digest of the graph the view answers from: the digest of the manifest its link result was made from
    /// (<see cref="CodeGraphSymbolsFile.Graph"/>), which moves as the base the view stands on moves, with every file as the
    /// view holds it - its blob, its state, the implementation that read it and its extract, never when it was last looked
    /// at - so an agent's view moves with the agent's own writes too, where the base's digest alone does not. What tells a
    /// kept page the graph it was computed on is the graph it is asked of now: a step that wrote since page 1 recounts its
    /// later pages, and says so. Computed once a view, where first asked.
    /// </summary>
    public string Graph => _graph.Value;

    private readonly Lazy<string> _graph;

    /// <summary>The digest <see cref="Graph"/> answers, of the view <paramref name="read"/> looked up by <paramref name="lookups"/>.</summary>
    private static string GraphOf(CodebaseGraphRead read, IGraphLookups lookups)
        => FileSystem.FileContentHash.Of(stream => System.Text.Json.JsonSerializer.Serialize(
            stream,
            new
            {
                graph = lookups.Graph,
                files = read.Files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => new { path = file.Key, file.Value.Blob, file.Value.State, file.Value.Language, file.Value.Extract }),
            },
            FileSystem.JsonStateFile.LineOptions));

    /// <summary>The tree, absolute.</summary>
    public string Tree => _read.Tree;

    /// <summary>How many files the view holds.</summary>
    public int FileCount => _read.Files.Count;

    /// <summary>How many declarations the view holds: its nodes that are code declarations, files and projects left out.</summary>
    public int DeclarationCount => CodeNodeKinds.Extracted.Sum(kind => _held.OfKind(kind).Count());

    /// <summary>
    /// The view's most central declarations, most first: each by how many files other than its own hold a reference that
    /// binds to it - over calls, references, instantiations, inheritance, implementations and dispatches, a test file's never -
    /// raised by how its name matches <paramref name="task"/> as <see cref="Find"/> weighs a name's words: the share of the
    /// task's words its name holds whole, each weighed by how often the task says it and how rare it is among the view's
    /// names, a name that holds them all raised by <see cref="TaskRaise"/>. Ties broken by id; no declaration of a file the
    /// view holds as generated, nor of one that declares a test.
    /// </summary>
    /// <param name="task">The task the centrality is raised for - a run's inputs, a side-task's message - or empty for none.</param>
    public IReadOnlyList<GraphCard> Central(string task) => [.. CentralIds(task).Select(Card)];

    /// <summary>The declarations <see cref="Central"/> gives, by id, no card of any made: a card counts a node's callers and callees, and what ranks one needs neither.</summary>
    /// <param name="task">The task the centrality is raised for, or empty for none.</param>
    internal IReadOnlyList<string> CentralIds(string task)
    {
        ArgumentNullException.ThrowIfNull(task);

        var terms = new Terms(Split(task), _held.WeightOf);

        return [.. _held.Ids
            .Where(id => !_held.Symbol(id)!.Paths.Any(path => _held.IsTestFile(path)))
            .Where(id => CodeNodeKinds.Extracted.Contains(_held.Symbol(id)!.Kind, StringComparer.Ordinal))
            .Where(id => !Generated(CardPathOf(id)))
            .Select(id => (Id: id, Centrality: CentralityOf(id, terms)))
            .OrderByDescending(scored => scored.Centrality.Files + (scored.Centrality.Named * TaskRaise))
            .ThenBy(scored => scored.Id, StringComparer.Ordinal)
            .Select(scored => scored.Id)];
    }

    /// <summary>
    /// What <see cref="Central"/> ranks the node <paramref name="id"/> names by: how many files other than its own, and
    /// other than a test's, hold a reference that binds to it, and the share of <paramref name="task"/>'s weight its name
    /// holds, from 0 to 1.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="task">The task the centrality is raised for, or empty for none.</param>
    internal (int Files, double Named) CentralityOf(string id, string task) => CentralityOf(id, new Terms(Split(task), _held.WeightOf));

    /// <inheritdoc cref="CentralityOf(string, string)"/>
    private (int Files, double Named) CentralityOf(string id, Terms terms)
    {
        IReadOnlyList<string> own = _held.Symbol(id) is { } symbol ? symbol.Paths : [];

        // A test's reference is the test's, not the code's use of it: no test file counts.
        return (
            Steps(id, Binding).Select(step => CardPathOf(step.To)).Where(path => !own.Contains(path, StringComparer.Ordinal) && !_held.IsTestFile(path)).Distinct(StringComparer.Ordinal).Count(),
            terms.Whole > 0 ? NameWeight(_held.Words(id), terms) / terms.Whole : 0);
    }

    /// <summary>The edges a declaration's centrality counts: what binds to it, from the side of what it binds from.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Binding =
    [
        (GraphSide.In, CodeEdgeKinds.Calls),
        (GraphSide.In, CodeEdgeKinds.References),
        (GraphSide.In, CodeEdgeKinds.Instantiates),
        (GraphSide.In, CodeEdgeKinds.Inherits),
        (GraphSide.In, CodeEdgeKinds.Implements),
        (GraphSide.In, CodeEdgeKinds.Dispatches),
    ];

    /// <summary>
    /// How far a name that holds every word of the task is raised among the view's most central declarations
    /// (<see cref="Central"/>): as far as ten other files' references bind it, a name holding part of the task's weight
    /// raised by that part.
    /// </summary>
    public const int TaskRaise = 10;

    /// <summary>
    /// The files, by path, whose extract the view no longer holds - one that does not read, or is not there, or no longer
    /// declares what the link names - and of which an answer so lost something: what each holds is untold, never nothing, so every
    /// change of a walk of what changes affect meets its doubt (<see cref="CodebaseAffected"/>). An answer of the graph's lookups on the
    /// disk needs no extract, so it lost nothing and names none; what reads extracts themselves is told of those once it read them.
    /// </summary>
    public IReadOnlyList<string> Unheld => [.. _held.Unheld];

    /// <summary>The files of <see cref="Unheld"/>, looked up by path.</summary>

    /// <summary>
    /// The files, by path, the view holds as given to no implementation (<see cref="CodeFileStates.Untold"/>) - its read
    /// failed, its claimants disagree - where one the graph uses claims it (<see cref="CodebaseGraphRead.MayRead"/>): what each
    /// holds may be code the graph reads, and is untold, never nothing, so each is named by what changes affect
    /// (<see cref="CodebaseAffected"/>), whether the file changed or not.
    /// </summary>
    public IReadOnlyList<string> Untold => _held.Untold;

    /// <summary>
    /// The file at <paramref name="full"/> by the path the view names its files by - relative to the tree the view is of,
    /// with forward separators - where it is beneath that tree; null where it is not, a file of another tree, which the view
    /// says nothing of whatever path it has there. The one rule a file a step read, searched or wrote is matched to the view
    /// by: the graph tool's, through which the runtime's reads are given their declarations and narrowed
    /// (<c>CodebaseGraphTool.PathOf</c>), and a step's working set's, which places its reads and writes on the view of the
    /// tree it read - so a file of the main checkout is never matched to the view of a reader's own tree, nor the reverse.
    /// </summary>
    /// <param name="full">The file, absolute.</param>
    /// <param name="comparison">How the tree's file system compares names.</param>
    public string? PathOf(string full, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(full);

        return Agents.Policy.AgentPolicy.Beneath(Tree, full, comparison);
    }

    /// <summary>
    /// The path the view holds <paramref name="path"/> at - as given, or with its backslashes read as separators, as a path
    /// typed on Windows is - or null where it holds neither.
    /// </summary>
    /// <param name="path">A path an agent or a person wrote, relative to the tree.</param>
    public string? HeldPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return _read.Files.ContainsKey(path) ? path
            : CodeGraphIds.Slashed(path) is var slashed && _read.Files.ContainsKey(slashed) ? slashed
            : null;
    }

    /// <summary>
    /// The path the view holds <paramref name="path"/> at, as <see cref="HeldPath(string)"/> finds it - and, where the tree's
    /// file system finds a name in any case (<paramref name="comparison"/> ignores case), the one file the view holds that
    /// the path names in another case: never one of two the view holds that differ in their case alone.
    /// </summary>
    /// <param name="path">A path an agent or a person wrote, relative to the tree.</param>
    /// <param name="comparison">How the tree's file system compares names, as it answers for itself.</param>
    public string? HeldPath(string path, StringComparison comparison)
    {
        var held = HeldPath(path);

        if (held is not null || comparison != StringComparison.OrdinalIgnoreCase)
        {
            return held;
        }

        return _folded.Value[CodeGraphIds.Slashed(path)].ToList() is [var one] ? one : null;
    }

    /// <summary>
    /// The view's entry of the file it holds at <paramref name="held"/> - its state, its size and its lines as the graph read
    /// them - or null where it holds none there.
    /// </summary>
    /// <param name="held">The path the view holds the file at (<see cref="HeldPath(string, StringComparison)"/>).</param>
    public CodeGraphFileEntry? FileAt(string held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return _read.Files.GetValueOrDefault(held);
    }

    /// <summary>
    /// Resolves <paramref name="symbol"/> - a handle, an id, a <c>path:line</c>, a qualified name (or one written with some
    /// of its scopes, its last parts) or a simple name - to the node it names, its candidates, or none.
    /// </summary>
    /// <param name="symbol">What an agent wrote: a handle, an id, a <c>path:line</c>, a qualified name or a simple name.</param>
    public GraphResolve Resolve(string symbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        var (exact, named) = Naming(symbol);

        if (exact is not null)
        {
            return GraphResolve.One(exact);
        }

        // The first rule a name is read by that names any node decides: a qualified name before a simple one, and so on.
        IReadOnlyList<string> ids = named.Select(rule => rule.Ids).FirstOrDefault(found => found.Count > 0) ?? [];

        // A constructor its language names as its type is the type's: who names the type means the type.
        if (ids.Count > 1)
        {
            var all = ids.ToHashSet(StringComparer.Ordinal);
            ids = [.. ids.Where(id => !(PartsOf(id) is [var at, ..] && at.Node.SubKind == CodeSubKinds.Constructor && at.Node.Parent?.Whole() is { } type && all.Contains(type)))];
        }

        return ids.Count switch
        {
            0 => GraphResolve.None,
            1 => GraphResolve.One(Card(ids[0])),
            _ => GraphResolve.Many([.. ids.Select(Card).OrderBy(card => card.Id, StringComparer.Ordinal)]),
        };
    }

    /// <summary>
    /// The node <paramref name="symbol"/> names by itself - by its handle, its id or a <c>path:line</c>, as <see cref="Resolve"/>
    /// reads them first - or null where it names none so and is read as a name.
    /// </summary>
    /// <param name="symbol">What an agent wrote.</param>
    public GraphCard? NamedExactly(string symbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        return Naming(symbol).Exact;
    }

    /// <summary>
    /// Every declaration the view holds that <paramref name="data"/> names: the one node it names by itself - its handle, its
    /// id, a <c>path:line</c> - or else every node any rule a name is read by finds, where <see cref="Resolve"/> takes the
    /// first rule that finds one - by its qualified name (a key path as written, <c>Logging.LogLevel["Microsoft.AspNetCore"]</c>,
    /// or in single quotes), by its simple name, by one written with its language's own separators (<see cref="Dotted"/>) or
    /// spelt as a key path is (<see cref="CodeKeyPaths.Dotted"/>: <c>Logging:LogLevel:Microsoft.AspNetCore</c>), by a
    /// qualified name it ends with at a place, by a key whose own name spells it (<see cref="NamedBy"/>), by the loose form of a
    /// key path - a dotted text whose names' own dots are written as they are, <c>Logging.LogLevel.Microsoft.AspNetCore</c>,
    /// asking of every key it may mean - and, last, by a name as its language compares it - each once, ordered by
    /// id then by path: the definers of the data, whose calls, uses, references, inheritors, implementations and overrides the
    /// <c>sites</c> operation answers beside them. A data the view holds no declaration of answers empty, which that answer says - the graph's
    /// silence is never read as the data's absence, for the text search answers beside it.
    /// </summary>
    /// <param name="data">What an agent wrote: a symbol as <see cref="Resolve"/> reads one, a key path, a diagnostic id.</param>
    public IReadOnlyList<GraphCard> DefinersOf(string data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(data);

        var (exact, named) = Naming(data);

        if (exact is not null)
        {
            return [exact];
        }

        return [.. named.SelectMany(rule => rule.Ids).Distinct(StringComparer.Ordinal).Where(Holds).Select(Card)
            .OrderBy(card => card.Id, StringComparer.Ordinal).ThenBy(card => card.Path, StringComparer.Ordinal)];
    }

    /// <summary>
    /// What <paramref name="symbol"/> names, by the one reading of what an agent writes that <see cref="Resolve"/> and
    /// <see cref="DefinersOf"/> share: the node it names by itself - its handle, its id, or a <c>path:line</c>, a path written
    /// with backslashes read as the file the view holds, as a path typed on Windows is - or, where it names none so, the
    /// ids each rule a name is read by finds, in the rules' order (<see cref="NamedBy"/>).
    /// </summary>
    private (GraphCard? Exact, IEnumerable<NamedRule> Named) Naming(string symbol)
    {
        if (_held.Handled(symbol) is { } byHandle)
        {
            return (Card(byHandle), []);
        }

        if (Holds(symbol))
        {
            return (Card(symbol), []);
        }

        if (HeldPath(symbol) is { } held && held != symbol)
        {
            return Naming(held);
        }

        return AtLine(symbol) is { } atLine ? (atLine, []) : (null, NamedBy(symbol));
    }

    /// <summary>
    /// The ids each rule a written name is read by finds, in the rules' order: its qualified name, its simple name, the
    /// qualified names it is written as with its language's own separators (<see cref="Dotted"/>) and as the writer writes a
    /// path with a quoted place (<see cref="CodeKeyPaths.Canonical"/>: one typed with single quotes, both marks or needless
    /// quotes, <c>Logging.LogLevel['Microsoft.AspNetCore']</c>, is read as <c>Logging.LogLevel["Microsoft.AspNetCore"]</c>,
    /// so every rule after reads the one written form), and as .NET's configuration spells a key path
    /// (<see cref="CodeKeyPaths.Dotted"/>: <c>Payments:TimeoutSeconds</c>, <c>Payments__TimeoutSeconds</c>,
    /// <c>Logging:LogLevel:Microsoft.AspNetCore</c>, each naming <c>Logging.LogLevel["Microsoft.AspNetCore"]</c>); the
    /// qualified names either ends at where one of its places begins (<see cref="CodeKeyPaths.EndsWithPlaces"/>) - a name
    /// written with some of its scopes (<c>Order.Total</c>, <c>LogLevel["Microsoft.AspNetCore"]</c>,
    /// <c>LogLevel['Microsoft.AspNetCore']</c>) names each node whose qualified name ends with it, and a data file's container by
    /// its whole path too (<c>Logging:LogLevel</c>, <c>Servers:0</c>, <see cref="NamedByPlaces"/>); each key whose own name
    /// spells such a path as .NET's configuration reads a key's name - an environment variable's
    /// (<c>Payments__TimeoutSeconds</c> under a compose file's <c>environment</c>), a settings file's flat key - which names
    /// that path wherever it stands (<see cref="CodeKeyPaths.Spellings"/>); then the loose form
    /// (<see cref="CodeKeyPaths.Unescaped"/>): a dotted text whose names' own dots are written as they are,
    /// <c>Logging.LogLevel.Microsoft.AspNetCore</c>, asks of every key whose path so written is that text - the nested key and
    /// the one named <c>Microsoft.AspNetCore</c> alike - each read as it is written; and, last, a name as its language compares
    /// it, each part by the declaration that part names (<see cref="FileDeclarations.Alike"/>, over every node of a language
    /// that compares some name by a fold): <c>payments.refund</c> names PHP's <c>Refund</c> of class <c>Payments</c>. A key path in any spelling so finds the
    /// same keys, and a name the earlier rules find resolves as it did. Each rule says whether it reads the name as it is
    /// written - by itself, with its language's own separators as dots, and either with some of its scopes - or as the key
    /// path it spells, the keys whose own names spell that path among them (<see cref="NamedRule"/>): the one owner of which
    /// form found a definer, which a <c>sites</c> answer reads the data by (<see cref="SitesSearch"/>).
    /// </summary>
    private IEnumerable<NamedRule> NamedBy(string symbol)
    {
        yield return new([.. _held.Qualified(symbol)], AsWritten: true);
        yield return new([.. _held.Simple(symbol)], AsWritten: true);

        var forms = Forms(symbol);

        foreach (var form in forms.Where(form => form.Text != symbol))
        {
            yield return new([.. _held.Qualified(form.Text)], form.AsWritten);
        }

        // A name written with some of its scopes names each node named by its last place - as it is written, a data file's
        // item with its brackets as its key is named, a quoted name by the name it reads - whose qualified name ends with it
        // where one of its places begins.
        foreach (var form in forms.Where(form => SelectorName(form.Text) is null))
        {
            if (CodeKeyPaths.Last(form.Text) is var last && last != form.Text)
            {
                yield return new([.. _held.Simple(last).Where(id => NamedByPlaces(Card(id), form.Text))], form.AsWritten);
            }
        }

        foreach (var spelt in forms.SelectMany(form => CodeKeyPaths.Spellings(form.Text)).Distinct(StringComparer.Ordinal))
        {
            yield return new([.. _held.Simple(spelt).Where(id => string.Equals(Card(id).SubKind, CodeSubKinds.Key, StringComparison.Ordinal))], AsWritten: false);
        }

        // Then the loose form of the text as typed - its quoted names' dots as they are - beside the nested keys of the
        // same dots the rules before name: every key the text may mean. Of the typed text as it is typed, never of a path
        // it is spelt as and never with its quoted names unescaped: so a path typed in brackets, in either mark, finds by
        // this rule a key alone whose loose form is that very text, and none of the keys its quoted names' dots would spell.
        yield return new([.. _held.Loose(forms[0].Text)], AsWritten: true);

        // Last: each node of a language that compares a name by a fold, named so - the text as typed in another case, each part
        // by the rule of the declaration that part names (FileDeclarations.Alike) - so payments.refund names PHP's Refund of
        // class Payments, and ratelimit MSBuild's property RateLimit, where no rule before names it as it is written.
        yield return new([.. Folded(symbol).Select(card => card.Id)], AsWritten: true);
    }

    /// <summary>
    /// Whether <paramref name="card"/>'s qualified name ends with the places <paramref name="places"/> names
    /// (<see cref="CodeKeyPaths.EndsWithPlaces"/>); a section, whose qualified name begins with its file's path, by the path it
    /// stands at in the file (<see cref="CodeKeyPaths.OfSection"/>) - the whole of it or the last places: a data file's
    /// container is named by its key path from the file's top as a key is, <c>Logging.LogLevel</c>, <c>Servers[0]</c>.
    /// </summary>
    private static bool NamedByPlaces(GraphCard card, string places)
        => string.Equals(card.Kind, CodeNodeKinds.Section, StringComparison.Ordinal) && CodeKeyPaths.OfSection(card.Qualified, card.Path) is { } path
            ? string.Equals(path, places, StringComparison.Ordinal) || CodeKeyPaths.EndsWithPlaces(path, places)
            : CodeKeyPaths.EndsWithPlaces(card.Qualified, places);

    /// <summary>The ids one rule a written name is read by finds (<see cref="NamedBy"/>), and whether it reads the name as it is written or as the key path it spells.</summary>
    private readonly record struct NamedRule(IReadOnlyList<string> Ids, bool AsWritten);

    /// <summary>
    /// The qualified names <paramref name="symbol"/> may be written as, each once: with its language's own separators written
    /// as dots (<see cref="Dotted"/>), the name as it is written; where that holds a place quoted in brackets, the path as the
    /// writer writes it (<see cref="CodeKeyPaths.Canonical"/>) - one typed with single quotes, both marks or needless quotes
    /// is read as <see cref="CodeKeyPaths.Name"/> writes it, so every rule after reads the one written form; and, where it is
    /// spelt as .NET's configuration spells a key path (<see cref="SpeltAsAKeyPath"/>), that path, as the key's own reader
    /// writes it.
    /// </summary>
    private static IReadOnlyList<(string Text, bool AsWritten)> Forms(string symbol)
    {
        // The text as typed, its language's separators read as dots: always the first, the one the loose rule asks of.
        var dotted = Dotted(symbol);
        var forms = new List<(string Text, bool AsWritten)> { (dotted, true) };
        var written = CodeKeyPaths.Canonical(dotted);

        if (written != dotted)
        {
            forms.Add((written, true));
        }

        if (SpeltAsAKeyPath(symbol) is { } spelt && spelt != written)
        {
            forms.Add((spelt, false));
        }

        return forms;
    }

    /// <summary>
    /// The key path <paramref name="symbol"/> spells as .NET's configuration spells one - its places parted by colons or by
    /// double underscores (<see cref="CodeKeyPaths.Dotted"/>) - or null where it spells none so, or is a rule's selector
    /// (<see cref="SelectorName"/>), which is never a key path: <c>.card__title</c> is the class <c>card__title</c>, as BEM
    /// names an element of a block, never the path <c>.card.title</c>.
    /// </summary>
    private static string? SpeltAsAKeyPath(string symbol) => SelectorName(symbol) is null ? CodeKeyPaths.Dotted(symbol) : null;

    /// <summary>
    /// What a <c>sites</c> answer looks for <paramref name="data"/> by in the literals and in the text it searches
    /// (<see cref="GraphSitesSearch"/>), the data asked by a name, its definers <paramref name="definers"/>
    /// (<see cref="DefinersOf"/>): the word code and data write it by, and each key path it names as an environment variable
    /// writes one. The word is the name of the node the data names by itself - its handle, its id, a <c>path:line</c> - else
    /// the selector it is written as, a rule's (<c>.btn</c>, <c>.card__title</c>), whole; else its last name
    /// (<see cref="CodeKeyPaths.LastName"/>) - <c>Total</c> of <c>Order.Total</c> and of <c>Order::Total</c>,
    /// <c>Microsoft.AspNetCore</c> of <c>Logging.LogLevel["Microsoft.AspNetCore"]</c> and of
    /// <c>Logging:LogLevel:Microsoft.AspNetCore</c>, <c>this[]</c> of
    /// <c>Canvas.this[]</c> - read as a key path where it is spelt as one (<see cref="SpeltAsAKeyPath"/>): where it names a key;
    /// where its definers, none a key, are found only by the path it spells - a member the options pattern binds a section to,
    /// <c>Api.JwtSettings.Secret</c> of <c>JwtSettings:Secret</c>; and where nothing names it and it is written as no node's id and
    /// no file's line (<see cref="WrittenAsAPlace"/>) - <c>TimeoutSeconds</c> of <c>Payments:TimeoutSeconds</c> and of
    /// <c>Payments__TimeoutSeconds</c>, <c>Secret</c> of <c>JwtSettings:Secret</c>. Where none of its definers is a key and one was
    /// found by it as it is written - by its name, its qualified name, or with some of its scopes, as the one reading of a name
    /// says (<see cref="NamedBy"/>) - it is read as that name, as code that declares <c>RETRY__LIMIT</c> writes it:
    /// <c>RETRY__LIMIT</c> of <c>Retry.RETRY__LIMIT</c>, <c>__validate</c> of <c>Foo.__validate</c>. The key paths are those of the
    /// keys among its definers, and the path the data spells where it is read as one, each as an environment variable writes it
    /// (<see cref="CodeKeyPaths.Environment"/>): <c>Payments__TimeoutSeconds</c>, which no whole word of its last key is held by.
    /// A node the data names by itself, a selector, and a name read as the name it is written as spell no path of their own.
    /// A name no source writes as the graph spells it - an operator's, an indexer's, a setter's, an unnamed constructor's -
    /// is looked for as a source writes it, and a last name that holds a double underscore is looked for as it is written
    /// beside the last key of the path it would spell (<see cref="SearchBy"/>).
    /// </summary>
    /// <param name="data">The data as it is written, asked by a name.</param>
    /// <param name="definers">The data's definers.</param>
    public GraphSitesSearch SitesSearch(string data, IReadOnlyList<GraphCard> definers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(data);
        ArgumentNullException.ThrowIfNull(definers);

        var keys = definers.Where(card => string.Equals(card.SubKind, CodeSubKinds.Key, StringComparison.Ordinal)).ToList();
        var (exact, named) = Naming(data);
        var spelt = exact is null && SpeltAsAKeyPath(data) is { } path
            && (keys.Count > 0 || (definers.Count > 0 ? !FoundAsWritten(named, definers) : !WrittenAsAPlace(data)))
            ? path
            : null;

        // A node the data names by itself is searched by its own name, its holder read off its qualified name, however the
        // data asks of it: its handle, its id, a path:line, or its name; a constructor its language calls by its type's name
        // alone is read so where the node is that language's, and as the file searched says where no node is named.
        return SearchBy(
            exact?.Qualified ?? data,
            exact?.Name,
            spelt,
            keys.Select(card => card.Qualified),
            exact is null ? null : CodeGraphExtractors.OfThisBuild.Find(CodeGraphIds.Scheme(exact.Id))?.UnnamedConstructor == exact.Name);
    }

    /// <summary>
    /// What a file's text is asked for where the graph does not answer whether the file still declares
    /// <paramref name="symbol"/> (<see cref="DeclarationsUntold"/>): what a source must write where it declares it, so a text
    /// that holds none of it declares it no longer. The symbol is read as a written name is - no white space round it, its
    /// parameters and its type arguments taken off, a node's id read as the name after its file or its project, a name in a
    /// database's quotes as the name in them - and then searched as a <c>sites</c> answer searches a name
    /// (<see cref="SitesSearch"/>). Asked of a symbol that holds a name (<see cref="HoldsNoName"/>).
    /// </summary>
    /// <param name="symbol">The symbol, as a person or an agent wrote it.</param>
    /// <param name="placed">Whether the part of the symbol before its last colon is a file, so the symbol is that file's line; null where any part is taken.</param>
    /// <exception cref="ArgumentException">The symbol holds no name a source writes: a separator alone, a file's line.</exception>
    public GraphSitesSearch DeclarationSearch(string symbol, Func<string, bool>? placed = null)
    {
        var name = SourcedOrRefused(symbol, placed);
        return SitesSearch(name, DefinersOf(name));
    }

    /// <summary>
    /// <see cref="DeclarationSearch"/> where no graph is there to ask what the symbol names: its last name, and - where it is
    /// spelt as a key path - that path's last key and the path beside it, for nothing says which of the two it is.
    /// </summary>
    /// <param name="symbol">The symbol, as a person or an agent wrote it.</param>
    /// <exception cref="ArgumentException">The symbol holds no name a source writes.</exception>
    /// <param name="placed">Whether the part of the symbol before its last colon is a file, so the symbol is that file's line; null where any part is taken.</param>
    internal static GraphSitesSearch DeclarationSearchWithNoGraph(string symbol, Func<string, bool>? placed = null)
    {
        var name = SourcedOrRefused(symbol, placed);
        return SearchBy(name, name: null, SpeltAsAKeyPath(name), keys: [], typed: null);
    }

    /// <summary>What a source must write of <paramref name="symbol"/> (<see cref="Sourced"/>), which holds a name.</summary>
    private static string SourcedOrRefused(string symbol, Func<string, bool>? placed)
        => Sourced(symbol, placed) ?? throw new ArgumentException($"'{symbol}' holds no name a source writes.", nameof(symbol));

    /// <summary>
    /// The search of <paramref name="data"/>, the one owner of how a name the graph or an agent spells is written in a source:
    /// by the name of the node it names by itself, the selector it is written as, the operator it names or its last name
    /// (<see cref="GraphSitesSearch.Named"/>, which says what each is written as), and by each key path it names as an
    /// environment variable writes one; and, where it is read as a key path, by its last name as it is written where that
    /// holds a double underscore - <c>stg_stripe__payments</c> of <c>dbo.stg_stripe__payments</c>, which no whole word of the
    /// path's last key is held by. A name that leaves none - a separator alone - is looked for as it is written. A last name a
    /// language gives a constructor its source calls by its type's name alone (<see cref="ICodeGraphExtractor.UnnamedConstructor"/>)
    /// is read so as <paramref name="typed"/> says.
    /// </summary>
    /// <param name="data">The name searched, as it is written.</param>
    /// <param name="name">The name of the node it names by itself; null where it names none.</param>
    /// <param name="spelt">The key path it is read as; null where it is read as none.</param>
    /// <param name="keys">The key paths of the keys among its definers.</param>
    /// <param name="typed">
    /// Whether a last name such as Dart's <c>new</c> is that language's unnamed constructor of the type before it: true where the
    /// node the name names is that language's, false where it is another's, and null where no node is known - decided by the
    /// file searched (<see cref="GraphSitesSearch.OfFile(string, CodeText)"/>).
    /// </param>
    private static GraphSitesSearch SearchBy(string data, string? name, string? spelt, IEnumerable<string> keys, bool? typed)
    {
        var dotted = Dotted(data);
        var word = name ?? (SelectorName(data) is not null ? data : CodeOperator.In(data)?.Name ?? CodeKeyPaths.LastName(spelt ?? dotted));
        var written = spelt is not null && CodeKeyPaths.LastName(dotted) is var last && last.Contains(GraphSitesSearch.Separator, StringComparison.Ordinal) ? last : null;
        var unnamed = CodeGraphExtractors.OfThisBuild.All.Any(extractor => extractor.UnnamedConstructor == word);

        return GraphSitesSearch.Named(
            word.Length > 0 ? word : data,
            unnamed && dotted.Length > word.Length + 1 && dotted[^(word.Length + 1)] == '.' ? CodeKeyPaths.LastName(dotted[..^(word.Length + 1)]) : null,
            typed,
            written,
            keys.Append(spelt).OfType<string>().Select(CodeKeyPaths.Environment).OfType<string>());
    }

    /// <summary>
    /// <paramref name="symbol"/> without its parameters - a method's, <c>TokenOf(string)</c> naming <c>TokenOf</c>, an
    /// operator's after its own sign, <c>operator()(int)</c> naming <c>operator()</c>, an indexer's, <c>this[int]</c> naming
    /// <c>this[]</c> - as every reader of a written name reads it: a prompt's names, a class's site and home, and a deleted
    /// site's symbol. What names a file, or holds none, stands as it is written.
    /// </summary>
    /// <param name="symbol">The name, as a prompt, a plan or a record wrote it.</param>
    internal static string SymbolNamed(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        return CodeOperator.In(symbol) is { } operation ? symbol[..operation.End] : NamesAFile(symbol) ? symbol : WithoutParameters(symbol);
    }

    /// <summary><paramref name="name"/>, no operator's, up to its first parenthesis - but one a place in brackets holds, which is a key's own text - an indexer's parameters taken from its brackets.</summary>
    private static string WithoutParameters(string name)
    {
        const string Indexer = "this[";

        var named = name.IndexOf('(', StringComparison.Ordinal) is > 0 and var parameters && name.LastIndexOf('[', parameters) <= name.LastIndexOf(']', parameters)
            ? name[..parameters].TrimEnd()
            : name;
        var at = named.EndsWith(']') ? named.LastIndexOf(Indexer, StringComparison.Ordinal) : -1;

        return at >= 0 && (at == 0 || named[at - 1] is '.' or ':') && char.IsLetter(named[at + Indexer.Length]) ? $"{named[..at]}{Indexer}]" : named;
    }

    /// <summary>
    /// <paramref name="name"/> without the type arguments and the count of type parameters its places are written with -
    /// <c>Cache&lt;T&gt;.Get</c> and <c>Cache`1.Get</c> are <c>Cache.Get</c> - each such list one that ends a place: a list
    /// anything else follows is the name's own text.
    /// </summary>
    private static string WithoutTypeArguments(string name)
    {
        if (name.AsSpan().IndexOfAny('<', '`') < 0)
        {
            return name;
        }

        // Where each '<' is closed, read once, however deep the lists nest.
        var closed = new Dictionary<int, int>();
        var open = new Stack<int>();

        for (var at = 0; at < name.Length; at++)
        {
            if (name[at] == '<')
            {
                open.Push(at);
            }
            else if (name[at] == '>' && open.TryPop(out var opened))
            {
                closed[opened] = at + 1;
            }
        }

        var made = new System.Text.StringBuilder(name.Length);

        for (var at = 0; at < name.Length;)
        {
            var end = at;

            if (at > 0 && WordCharacter(name[at - 1]))
            {
                if (name[at] == '<' && closed.TryGetValue(at, out var past))
                {
                    end = past;
                }
                else if (name[at] == '`')
                {
                    for (end++; end < name.Length && char.IsAsciiDigit(name[end]); end++)
                    {
                    }
                }
            }

            if (end > at + 1 && (end == name.Length || name[end] is '.' or ':' or '\\' or '('))
            {
                at = end;
                continue;
            }

            made.Append(name[at++]);
        }

        return made.ToString();
    }

    /// <summary>
    /// What a source must write of <paramref name="symbol"/> where it declares it, as a name is written
    /// (<see cref="DeclarationSearch"/>); null where the symbol holds no name - a file's line, as <paramref name="placed"/> reads
    /// one (<see cref="FileLine"/>), among them.
    /// </summary>
    private static string? Sourced(string symbol, Func<string, bool>? placed)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        var written = symbol.Trim();
        var node = NamesANode(written);

        if (node)
        {
            // A node's id: its language, then its file and a '#' or its project and a '/', then its name.
            var bound = CodeOperator.In(written)?.Word ?? (written.IndexOf('(', StringComparison.Ordinal) is > 0 and var parameters ? parameters : written.Length);
            var held = written[..bound];
            var from = held.LastIndexOf('#') is >= 0 and var file ? file : held.LastIndexOf('/') is >= 0 and var project ? project : held.IndexOf(':', StringComparison.Ordinal);
            written = written[(from + 1)..];
        }

        if (CodeOperator.In(written) is { } operation)
        {
            return written[..operation.End];
        }

        var name = Unquoted(WithoutTypeArguments(node ? WithoutParameters(written) : SymbolNamed(written)));

        return FileLine(name, placed) is not null || !name.Any(character => WordCharacter(character) || character == '$') ? null : name;
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> holds no name a source writes - a separator alone, a file's line, nothing - so nothing
    /// is searched for it (<see cref="DeclarationSearch"/>): a file's line names where something stood, never what stands
    /// there now. What a class-closure site's symbol is reads it (<see cref="Orchestration.ClassClosureRules.SiteSymbolOf"/>).
    /// </summary>
    /// <param name="symbol">The symbol, as a person or an agent wrote it.</param>
    /// <param name="placed">Whether the part of the symbol before its last colon is a file, so the symbol is that file's line; null where any part is taken.</param>
    internal static bool HoldsNoName(string symbol, Func<string, bool>? placed = null) => Sourced(symbol, placed) is null;

    /// <summary>
    /// The value <paramref name="symbol"/> writes a literal as a source writes it: a quoted one's (<see cref="QuotedValue"/>),
    /// or a number where the whole symbol reads as one (<see cref="ReadsAsANumber"/>), as it is written; null where it writes a
    /// name, a key that begins with a digit (<c>2FA</c>, <c>2FA.Enabled</c>, <c>2FA:Enabled</c>, <c>2FA__Enabled</c>) among them, or quotes
    /// nothing but white space. No declaration the graph holds is a literal's, so a literal is told by what a file's text holds.
    /// </summary>
    /// <param name="symbol">The symbol, as a person or an agent wrote it.</param>
    internal static string? LiteralValue(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        var written = symbol.Trim();

        return QuotedValue(written) is { } quoted ? (string.IsNullOrWhiteSpace(quoted) ? null : quoted)
            : ReadsAsANumber(written) ? written : null;
    }

    /// <summary>
    /// Whether <paramref name="written"/> reads as a number a source writes, whole: a sign or none; then digits in a base its
    /// mark names (<c>0x1F</c>, <c>0b101</c>, <c>0o17</c>), or decimal digits with a point among or before them and an
    /// exponent after them (<c>30</c>, <c>-1.5</c>, <c>.5</c>, <c>1e-5</c>), an underscore parting digits; then the suffix a
    /// type is written by, its letters and the digits of its width (<c>30L</c>, <c>1.5f</c>, <c>10m</c>, <c>123n</c>,
    /// <c>100u64</c>, <c>1usize</c>) - and no key path's separator (<see cref="CodeKeyPaths.Dotted"/>). A key that begins with a
    /// digit - <c>2FA</c>, <c>2FA.Enabled</c>, <c>2FA:Enabled</c>, <c>404__Page</c> - reads as no number.
    /// </summary>
    private static bool ReadsAsANumber(string written)
    {
        if (CodeKeyPaths.Dotted(written) is not null)
        {
            return false;
        }

        var at = written.Length > 0 && written[0] is '-' or '+' ? 1 : 0;

        // A run of digits, an underscore among them after the first.
        bool Digits(Func<char, bool> digit)
        {
            var from = at;

            while (at < written.Length && (digit(written[at]) || (written[at] == '_' && at > from)))
            {
                at++;
            }

            return at > from;
        }

        if (at + 1 < written.Length && written[at] == '0' && written[at + 1] is 'x' or 'X' or 'b' or 'B' or 'o' or 'O')
        {
            var mark = written[at + 1];
            at += 2;

            if (!Digits(mark is 'x' or 'X' ? char.IsAsciiHexDigit : mark is 'b' or 'B' ? digit => digit is '0' or '1' : digit => digit is >= '0' and <= '7'))
            {
                return false;
            }
        }
        else
        {
            var whole = Digits(char.IsAsciiDigit);
            var fraction = false;

            if (at < written.Length && written[at] == '.')
            {
                at++;
                fraction = Digits(char.IsAsciiDigit);
            }

            if (!whole && !fraction)
            {
                return false;
            }

            if (at < written.Length && written[at] is 'e' or 'E')
            {
                var exponent = at++;

                if (at < written.Length && written[at] is '-' or '+')
                {
                    at++;
                }

                if (!Digits(char.IsAsciiDigit))
                {
                    at = exponent;
                }
            }
        }

        // The suffix a type is written by: Rust's pointer-sized ones whole, or letters of a type and the digits of its width.
        if (written.AsSpan(at) is "isize" or "usize")
        {
            return true;
        }

        var letters = at;

        while (at < written.Length && written[at] is 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'd' or 'D' or 'm' or 'M' or 'n' or 'i' or 'j' or 'J' or 'z' or 'Z')
        {
            at++;
        }

        while (at > letters && at < written.Length && char.IsAsciiDigit(written[at]))
        {
            at++;
        }

        return at == written.Length;
    }

    /// <summary>
    /// The value a quoted <paramref name="data"/> asks by - its first and its last character one quote mark, single or
    /// double - or null where it asks by a name: a quoted literal is asked by its value alone, never the symbols, while a
    /// name is asked by everything the graph joins. The one reading of a quoted data: a <c>sites</c> answer's, the usage
    /// check of its tool, which refuses one whose value is empty or white space alone, and a deleted site's literal
    /// (<see cref="LiteralValue"/>).
    /// </summary>
    /// <param name="data">The data, as the call gives it.</param>
    public static string? QuotedValue(string data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var trimmed = data.Trim();
        return trimmed.Length >= 2 && trimmed[0] is '"' or '\'' && trimmed[^1] == trimmed[0] ? trimmed[1..^1] : null;
    }

    /// <summary>
    /// The file and the line <paramref name="symbol"/> is written as - a <c>path:line</c>, its part after its last colon digits
    /// alone and its part before it not empty - or null where it is written as none. Where <paramref name="placed"/> is given, it
    /// is asked whether the part before the colon is a file, so a key path a colon parts - .NET's configuration's
    /// <c>Servers:0</c> - is read as no file's line where the view holds no such file and no separator parts it. The one
    /// reading of a file's line: what names a file (<see cref="NamesAFile"/>), the node a symbol names at a line, what is no
    /// key path (<see cref="WrittenAsAPlace"/>), and what holds no name (<see cref="HoldsNoName"/>).
    /// </summary>
    /// <param name="symbol">What an agent or a person wrote.</param>
    /// <param name="placed">Whether the part before the colon is a file; null where any part is taken.</param>
    internal static (string File, string Line)? FileLine(string symbol, Func<string, bool>? placed = null)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        var colon = symbol.LastIndexOf(':');

        return colon > 0 && colon < symbol.Length - 1 && !symbol.AsSpan(colon + 1).ContainsAnyExceptInRange('0', '9')
            && (placed is null || placed(symbol[..colon]))
            ? (symbol[..colon], symbol[(colon + 1)..])
            : null;
    }

    /// <summary>
    /// Whether <paramref name="part"/>, the part of a written symbol before its last colon (<see cref="FileLine"/>), is a file: one
    /// a path separator parts, or one <paramref name="file"/> says is - a file the graph's view holds, and of a deleted site the
    /// site's own file by its path or its file's name. The one reading of whether a <c>path:line</c> names a file's line or a key
    /// path a colon parts (<c>Servers:0</c>, <c>Serilog:WriteTo:0</c>, <c>AllowedHosts:1</c>, none of them parted by a
    /// separator): what is no key path (<see cref="WrittenAsAPlace"/>) and what a deleted site's symbol names
    /// (<see cref="Orchestration.ClassClosureRules.SiteSymbolOf"/>) alike, so a line of a file the view no longer holds - moved or
    /// deleted - is a file's line in both.
    /// </summary>
    /// <param name="part">The part before the last colon.</param>
    /// <param name="file">Whether a part no separator parts is a file; null where none is known.</param>
    internal static bool FilePart(string part, Func<string, bool>? file)
    {
        ArgumentNullException.ThrowIfNull(part);

        return part.AsSpan().ContainsAny('/', '\\') || file?.Invoke(part) == true;
    }

    /// <summary><paramref name="name"/> with the last place of it, where a database's quotes hold it - <c>dbo.[Rates]</c>, <c>dbo."Rates"</c>, <c>`rates`</c> - written as the name they hold.</summary>
    private static string Unquoted(string name)
    {
        var opens = name.Length < 3 ? '\0' : name[^1] switch { ']' => '[', '"' => '"', '`' => '`', _ => '\0' };
        var open = opens == '\0' ? -1 : name.LastIndexOf(opens, name.Length - 2);

        if (open < 0 || open == name.Length - 2 || (open > 0 && name[open - 1] != '.') || name[open + 1] is '"' or '\'' || char.IsAsciiDigit(name[open + 1]))
        {
            return name;
        }

        return $"{name[..open]}{name[(open + 1)..^1]}";
    }

    /// <summary>Whether a rule of <paramref name="named"/> that reads a name as it is written (<see cref="NamedRule.AsWritten"/>) found one of <paramref name="definers"/>.</summary>
    private static bool FoundAsWritten(IEnumerable<NamedRule> named, IReadOnlyList<GraphCard> definers)
    {
        var found = named.Where(rule => rule.AsWritten).SelectMany(rule => rule.Ids).ToHashSet(StringComparer.Ordinal);

        return definers.Any(card => found.Contains(card.Id));
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> is written as a node's id is - its part before its first colon a language of this
    /// build, or <c>file</c> - or as a file's line - its part after its last colon digits alone, and its part before it a
    /// file the view holds or a path a separator parts (<see cref="FilePart"/>): what names a place by itself, and is never read
    /// as a key path, whether or not the view holds what it names.
    /// </summary>
    private bool WrittenAsAPlace(string symbol)
    {
        return NamesANode(symbol) || FileLine(symbol, file => FilePart(file, held => HeldPath(held) is not null)) is not null;
    }

    /// <summary>Whether <paramref name="symbol"/> is written as a node's id is: its part before its first colon a language of this build, or <c>file</c>; a name C++ or PHP parts by two colons is none.</summary>
    private static bool NamesANode(string symbol)
        => symbol.IndexOf(':', StringComparison.Ordinal) is > 0 and var first && !symbol.AsSpan(first).StartsWith("::", StringComparison.Ordinal)
            && (symbol[..first] == CodeNodeKinds.File || CodeGraphExtractors.OfThisBuild.Find(symbol[..first]) is not null);

    /// <summary>
    /// Every place the view holds a string literal whose value <paramref name="search"/> holds - a <c>sites</c> ask's
    /// (<see cref="GraphSitesSearch.Holds"/>) - each place among the literals of every extract the view holds
    /// (<see cref="FileExtract.Literals"/> - no node of the graph is a literal's, so this read of them is the one index of
    /// them), with the node whose code holds it - the file's own node for what its top holds outside its declarations - its
    /// file and its line. Ordered by path, then line. No literal is masked here: the answer that serves these places masks
    /// them as it computes, as it masks every line it shows.
    /// </summary>
    /// <param name="search">What a value is asked whether it holds, as the ask's text search asks each line.</param>
    public IReadOnlyList<GraphLiteralPlace> LiteralSites(GraphSitesSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);

        var places = new List<GraphLiteralPlace>();

        foreach (var (path, literals) in _held.Literals)
        {
            // Each literal asked as its file is read (GraphSitesSearch.OfFile), the one place a search is read by its file: Dart's
            // unnamed constructor's forms where Dart reads it, a member's in any other, and the file's language's name case.
            var ofFile = search.OfFile(path);

            foreach (var literal in literals)
            {
                if (!ofFile.Holds(literal.Value))
                {
                    continue;
                }

                foreach (var place in literal.Places)
                {
                    var id = place.Node is { } node && Holds(node) ? node : CodeGraphIds.FileId(path);
                    places.Add(new(Holds(id) ? Part(id, path) : null, path, place.Line, literal.Value));
                }
            }
        }

        return [.. places.OrderBy(place => place.Path, StringComparer.Ordinal).ThenBy(place => place.Line)];
    }

    /// <summary>
    /// The bare name of the class's or the id's selector <paramref name="word"/> is written as - <c>.btn-primary</c> is the
    /// class <c>btn-primary</c>, <c>#main</c> the id <c>main</c>: a dot or a hash and then letters, digits, hyphens and
    /// underscores alone, as a rule names a class or an id - or null where it is no such selector.
    /// </summary>
    /// <param name="word">The data as it is asked.</param>
    public static string? SelectorName(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        if (word.Length < 2 || word[0] is not ('.' or '#'))
        {
            return null;
        }

        foreach (var character in word.AsSpan(1))
        {
            if (!char.IsLetterOrDigit(character) && character is not ('-' or '_'))
            {
                return null;
            }
        }

        return word[1..];
    }

    /// <summary>Whether <paramref name="character"/> is one a word is made of, as a whole word's boundaries read it (<see cref="GraphWord.Whole"/>): a letter, a number or an underscore.</summary>
    internal static bool WordCharacter(char character) => char.IsLetter(character) || char.IsNumber(character) || character == '_';

    /// <summary>
    /// What a <c>sites</c> answer searches the file at <paramref name="path"/> by text for, beside what the graph answers of its
    /// data - each file for the first of these it is - or null where the graph answers what the file holds of the data, and
    /// the answer reads it from the graph alone: the graph does not answer what the file declares
    /// (<see cref="DeclarationsUntold"/>); the view holds it outlined, its values
    /// and text held by no literal of the graph; holds a reference of it named the data that the linker bound to nothing of
    /// that name (<paramref name="unbound"/>, <see cref="UnboundNaming"/>); or, for a quoted value, holds it at all, for the
    /// graph holds a value only where code writes it as a string literal. The one rule of what the graph's silence of a datum
    /// is never taken for.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as the reader spells it.</param>
    /// <param name="unbound">The files, as the view holds them, that hold a reference named the data the linker bound to nothing of that name.</param>
    /// <param name="value">Whether the data is a quoted value, asked by its value alone.</param>
    public GraphTextScope? TextScopeOf(string path, IReadOnlySet<string> unbound, bool value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(unbound);

        if (DeclarationsUntold(path) is { } untold)
        {
            return untold;
        }

        var held = HeldPath(path)!;

        return string.Equals(_read.Files[held].State, CodeFileStates.Outlined, StringComparison.Ordinal) ? new(GraphTextReason.Outlined)
            : unbound.Contains(held) ? new(GraphTextReason.Unbound)
            : value ? new(GraphTextReason.Value)
            : null;
    }

    /// <summary>
    /// Why the graph does not answer what the file at <paramref name="path"/> declares, so its silence of a declaration there
    /// is never taken for the declaration's absence - the first of these it is - or null where it answers: the view does not
    /// hold the file; holds it in a state no implementation of a language read it in (<see cref="ReadByALanguage"/>) - listed
    /// by the fallback alone, no extractor reading its language, or unreadable, ambiguous and the rest; holds it read, but no
    /// longer the extract it read (<see cref="Unheld"/>), its declarations in no answer; or is not sure of it
    /// (<see cref="UnsureOfFile"/>). The one rule of it, for whoever reads a file's text where the graph is silent: a
    /// <c>sites</c> answer (<see cref="TextScopeOf"/>) and the class closure's check of a deleted site. A declaration the
    /// graph does hold is there, whatever this says.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as the reader spells it.</param>
    public GraphTextScope? DeclarationsUntold(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return HeldPath(path) is not { } held ? new(GraphTextReason.Unheld)
            : !ReadByALanguage(held) ? new(GraphTextReason.Unread, _read.Files[held].State)
            : _held.Unheld.Contains(held) ? new(GraphTextReason.Unextracted)
            : UnsureOfFile(held) is not null ? new(GraphTextReason.Unsure)
            : null;
    }

    /// <summary>
    /// <see cref="DeclarationsUntold"/> in words, for whoever says that what the file at <paramref name="path"/> declares
    /// cannot be told: a clause, with the entry's own reason where it was not read and has one; null where the graph answers.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as the reader spells it.</param>
    public string? DeclarationsUntoldSaid(string path) => DeclarationsUntold(path) switch
    {
        null => null,
        { Reason: GraphTextReason.Unheld } => "the codebase graph does not hold the file",
        { Reason: GraphTextReason.Unread, State: CodeFileStates.Listed } => "the codebase graph lists the file only",
        { Reason: GraphTextReason.Unread } scope => $"the codebase graph holds the file {scope.State}{(_read.Files[HeldPath(path)!].Why is { } why ? $" ({why.TrimEnd().TrimEnd('.')})" : string.Empty)}",
        { Reason: GraphTextReason.Unextracted } => "the codebase graph no longer holds the file's extract",
        _ => $"the codebase graph is not sure of the file ({UnsureOfFile(path)})",
    };

    /// <summary>
    /// Whether an implementation of a language read the file the view holds at <paramref name="path"/> - it is parsed,
    /// outlined or generated - so the graph answers what it holds; not where it is listed by the fallback alone, or held in
    /// a state none read it in.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as the reader spells it.</param>
    public bool ReadByALanguage(string path)
        => HeldPath(path) is { } held && _read.Files.TryGetValue(held, out var entry)
            && entry.State is CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Generated;

    /// <summary>
    /// The files, by the path the view holds them at, a node of which makes a reference named one of <paramref name="names"/>
    /// that the linker bound to nothing of that name at the reference's line - external, or bound by none of the ways it
    /// was looked for - and is no probe (<see cref="ExtractReference.Probe"/>), which asks whether a declaration is there:
    /// where the graph could not tell what a reference of the name is, a sign it may be silent of a place that decides it,
    /// read of one datum at a time. A reference bound to a declaration of another name - one an import renames - is said
    /// so too. Counting every external reference of a file toward its unsureness (<see cref="UnsureOfFile"/>) would be no
    /// sign of a datum: what the repository does not declare - a library's members, the language's own - is most of them.
    /// </summary>
    /// <param name="names">The names asked of, each a reference's simple name.</param>
    public IReadOnlySet<string> UnboundNaming(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var files = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            // Where a reference of the name bound: each edge into a node of that name, and into each set of candidates one
            // is in - each set once - by the node it leaves and its line.
            var into = _held.Simple(name).SelectMany(OneDeclaration).Distinct(StringComparer.Ordinal).SelectMany(id => _held.In(id)).ToList();
            var bound = into.Where(edge => !IsCandidates(edge.From))
                .Concat(into.Select(edge => edge.From).Where(IsCandidates).Distinct(StringComparer.Ordinal).SelectMany(set => _held.In(set)))
                .Select(edge => (edge.From, edge.Line))
                .ToHashSet();

            foreach (var (path, from, line) in _held.References(name))
            {
                if (!bound.Contains((from, line)))
                {
                    files.Add(path);
                }
            }
        }

        return files;
    }

    /// <summary>
    /// The nodes <paramref name="query"/> names, bounded by <paramref name="limit"/> after <paramref name="offset"/>: those whose name holds the whole
    /// of it, its words in their order - the name itself first, then one that begins with it, then one with it inside (<see cref="AskedName"/>) -;
    /// where none does, those that hold every word of it, in their qualified name, their summary or their path, best first (<see cref="Score"/>). One
    /// word of several alone is no answer: nearly every node holds one. Generated code after every other, a tie by how near
    /// <paramref name="near"/> says each is to the step's own work, then by id.
    /// </summary>
    /// <param name="query">The name, or the words, split and folded as a name is.</param>
    /// <param name="kind">The one kind to keep, where it is given.</param>
    /// <param name="files">The files to keep the nodes of, each node as a file of them declares it; every one where it is null.</param>
    /// <param name="limit">The most to give.</param>
    /// <param name="offset">How many of the best to pass over first.</param>
    /// <param name="near">How near each node is to the step's own work, which breaks a tie; none where it is not given.</param>
    public GraphMatches Find(string query, string? kind, IEnumerable<string>? files, int limit, int offset, GraphNearness? near = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        var asked = new AskedName(query);
        var ranked = Ranked(Kept(files, () => _held.Like(asked.Names, asked.Qualifies)).Select(one => (one, (double)asked.HeldBy(one))), near);

        if (ranked.Count == 0 && new Terms(Split(query), _held.WeightOf) is { Whole: > 0 } terms)
        {
            ranked = Ranked(Kept(files, () => _held.Worded([.. terms.Count.Keys])).Where(one => HoldsEvery(one, terms)).Select(one => (one, Score(one, query, terms))), near);
        }

        return new GraphMatches([.. ranked.Skip(offset).Take(limit).Select(scored => CardOf(scored.Named, files))], ranked.Count);

        // Those of the kind asked, of the files asked or - where none is - of those the lookups give for the query.
        IEnumerable<GraphNamed> Kept(IEnumerable<string>? files, Func<IEnumerable<GraphNamed>> whole)
            => (files is null ? whole() : files.SelectMany(file => InFile(file).Select(id => (Id: id, Path: file))).DistinctBy(one => one.Id).Select(one => NamedIn(one.Id, one.Path)))
                .Where(named => kind is null || string.Equals(named.Kind, kind, StringComparison.Ordinal));
    }

    /// <summary>The card of what a query found: of its part in the file it was looked for in, where it was in some alone.</summary>
    private GraphCard CardOf(GraphNamed named, IEnumerable<string>? files) => files is null ? Card(named.Id) : Part(named.Id, named.Path) ?? Card(named.Id);

    /// <summary>Whether <paramref name="named"/>'s qualified name, its summary and its path hold every word of <paramref name="terms"/> between them.</summary>
    private static bool HoldsEvery(GraphNamed named, Terms terms)
        => terms.Count.Keys.Except(GraphLookupsHeld.WordsOf(named), StringComparer.Ordinal).FirstOrDefault() is null;

    /// <summary>
    /// Every node that holds a word of <paramref name="query"/>, with its score, best first: what the context pack seeds from, for a step's prompt
    /// names no one node - every match, weighed by its score, in the order <see cref="Find"/> gives nodes.
    /// </summary>
    /// <param name="query">The words to match, split and folded as a name is.</param>
    /// <returns>Each by what it is found by, no card of it made: a word of a prompt matches most of a large tree.</returns>
    internal IReadOnlyList<(GraphNamed Named, double Score)> Scored(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        var terms = new Terms(Split(query), _held.WeightOf);

        return Ranked(_held.Named.Select(one => (one, Score(one, query, terms))), near: null);
    }

    /// <summary>The path the card of the node <paramref name="id"/> says (<see cref="Card(string)"/>), no card made; empty for one that stands in no file.</summary>
    /// <param name="id">A node's id, the view's.</param>
    internal string CardPathOf(string id)
        => _held.SetOf(id) is null && _held.CandidatesOf(id) is null && _held.GeneratedOf(id) is null ? _held.Speaking(id)!.Path : string.Empty;

    /// <summary>What the node <paramref name="id"/> is found by as the file at <paramref name="path"/> declares it.</summary>
    private GraphNamed NamedIn(string id, string path)
    {
        var (where, node) = DeclaredIn(id, path) ?? _held.Speaking(id)!;
        return new GraphNamed(id, _held.Symbol(id)!.Kind, node.Name, node.Qualified.Whole(), where, node.Summary);
    }

    /// <summary>Those of <paramref name="scored"/> that score, in the one order nodes a query finds are given in: generated code last, then by score, by <paramref name="near"/>, by id.</summary>
    private List<(GraphNamed Named, double Score)> Ranked(IEnumerable<(GraphNamed Named, double Score)> scored, GraphNearness? near)
    {
        var ranked = scored
            .Where(scored => scored.Score > 0)
            .Select(scored => (scored.Named, scored.Score, Generated: Generated(scored.Named.Path)))
            .OrderBy(scored => scored.Generated)
            .ThenByDescending(scored => scored.Score)
            .ThenBy(scored => scored.Named.Id, StringComparer.Ordinal)
            .ToList();

        // How near a node is takes a walk to know, so only those that tie are asked of.
        for (int from = 0, to; near is not null && from < ranked.Count; from = to)
        {
            for (to = from + 1; to < ranked.Count && ranked[to].Generated == ranked[from].Generated && ranked[to].Score.Equals(ranked[from].Score);)
            {
                to++;
            }

            if (to - from > 1)
            {
                var tied = ranked.GetRange(from, to - from).OrderBy(scored => near.Of(scored.Named.Id, scored.Named.Path, scored.Named.Name)).ToList();

                for (var at = 0; at < tied.Count; at++)
                {
                    ranked[from + at] = tied[at];
                }
            }
        }

        return [.. ranked.Select(scored => (scored.Named, scored.Score))];
    }

    /// <summary>The files the view holds, by path.</summary>
    public IEnumerable<string> Paths => _read.Files.Keys;

    /// <summary>The files the view holds, each with its entry, by path.</summary>
    internal IReadOnlyDictionary<string, CodeGraphFileEntry> Files => _read.Files;

    /// <summary>The nodes the view holds, by id, its sets of files left out.</summary>
    internal IEnumerable<string> Nodes => _held.Ids;

    /// <summary>The nodes of the kind <paramref name="kind"/> the view holds, by id.</summary>
    /// <param name="kind">A kind of what an extract declares (<see cref="CodeNodeKinds"/>).</param>
    internal IEnumerable<string> NodesOf(string kind) => _held.OfKind(kind);

    /// <summary>What of the view is not bound, or was not read: what an answer that gives none, or some, says it may miss.</summary>
    internal CodebaseGraphNotBound NotBound => _notBound.Value;

    private readonly Lazy<CodebaseGraphNotBound> _notBound;

    /// <summary>Every place of the file at <paramref name="path"/> its extract says is not bound, or not read, with why.</summary>
    internal IReadOnlyList<ExtractDynamic> MarksIn(string path) => _held.Said(path)?.Marks ?? [];

    /// <summary>What the resolver of the file at <paramref name="path"/> lacked to bind it, or the project it declares.</summary>
    internal IReadOnlyList<ExtractLack> LacksIn(string path) => _held.Said(path)?.Lacks ?? [];

    /// <summary>The files, by path, that write a reference named <paramref name="name"/>, bound or not: none of them read.</summary>
    internal IReadOnlyList<string> FilesNaming(string name) => _held.FilesNaming(name);

    /// <summary>The files, by path, whose code no build compiles writes <paramref name="name"/> (<see cref="IGraphLookups.FilesLeavingOut"/>).</summary>
    /// <param name="name">A declaration's simple name.</param>
    internal IReadOnlyList<string> FilesLeavingOut(string name) => _held.FilesLeavingOut(name);

    /// <summary>Each file and line that writes a reference named <paramref name="name"/>, bound or not.</summary>
    internal IEnumerable<(string Path, int Line)> Writing(string name) => _held.References(name).Select(made => (made.Path, made.Line));

    /// <summary>What the walk of what changes affect asks of the view (<see cref="CodebaseAffected"/>), made the first time it is.</summary>
    internal CodebaseAffectedIndex Affecting => _affecting.Value;

    private readonly Lazy<CodebaseAffectedIndex> _affecting;

    /// <summary>
    /// What the type <paramref name="id"/> names, one only generated code declares, says of itself (<see cref="ExtractBuilt.Types"/>), and the
    /// project's file whose own code it is; null for every other node - a constructor or another member such code declares, a
    /// type that leads to nothing of the repository's.
    /// </summary>
    /// <param name="id">A node's id.</param>
    internal (ExtractBuiltType Type, string Path)? GeneratedType(string id) => _generatedTypes.Value.ById.TryGetValue(id, out var type) ? type : null;

    /// <summary>The ids of the types only the own code of the project whose file is at <paramref name="path"/> declares, in order (<see cref="GeneratedType"/>).</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal IEnumerable<string> GeneratedTypesOf(string path) => _generatedTypes.Value.ByPath[path];

    /// <summary>The files whose projects' own code declares such types, by path.</summary>
    internal IEnumerable<string> GeneratedTypeFiles => _generatedTypes.Value.ByPath.Select(types => types.Key);

    private readonly Lazy<(IReadOnlyDictionary<string, (ExtractBuiltType Type, string Path)> ById, ILookup<string, string> ByPath)> _generatedTypes;

    /// <summary>The kind of the node <paramref name="id"/> names (<see cref="CodeNodeKinds"/>), a set of files among them; null where the view holds none.</summary>
    /// <param name="id">A node's id.</param>
    internal string? KindOfNode(string id) => _held.KindOf(id);

    /// <summary>The nodes the file at <paramref name="path"/> declares a part of, by id, its own among them; none where the view holds no such file.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal IReadOnlyList<string> InFile(string path) => _held.InFile(path);

    /// <summary>The nodes whose qualified name is <paramref name="name"/>, by id.</summary>
    /// <param name="name">A qualified name.</param>
    internal IEnumerable<string> QualifiedAs(string name) => _held.Qualified(name);

    /// <summary>The extract of the file at <paramref name="path"/> as the view holds it; null where it keeps none.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal FileExtract? ExtractOf(string path) => _held.Extract(path);

    /// <summary>
    /// Whether its compiler bound the file at <paramref name="path"/> (<see cref="FileExtract.Bound"/>), as the lookups say it of each file the
    /// view is linked with; of one it keeps out of its links, as its extract says it. Null where the view keeps no extract of it.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal bool? BoundOf(string path) => (_held.Said(path)?.Bound) ?? _held.Extract(path)?.Bound;

    /// <summary>The files, by path, whose extract holds what a question of the whole view looks for: those it reads, and no other.</summary>
    /// <param name="asked">What it looks for.</param>
    internal IReadOnlyList<string> Answering(GraphFileAnswers asked) => _held.Answering(asked);

    /// <summary>What the code of the file at <paramref name="path"/> leaves unsaid of what it names (<see cref="GraphFileUnsaid"/>).</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal GraphFileUnsaid UnsaidOf(string path) => _held.Unsaid(path);

    /// <summary>The files that say what the code of the node <paramref name="id"/> names reaches: those that declare it, and those that say it of a node they do not declare.</summary>
    /// <param name="id">A node's id, or that of one no file declares.</param>
    internal IEnumerable<string> SayingOf(string id) => PathsOf(id).Union(_held.Saying(id), StringComparer.Ordinal);

    /// <summary>The files that declare the node <paramref name="id"/> names, a file's own among them; none of a node the view does not hold, nor of one no file declares.</summary>
    /// <param name="id">A node's id.</param>
    internal IReadOnlyList<string> PathsOf(string id) => _held.Symbol(id)?.Paths ?? [];

    /// <summary>Whether the view lists the file at <paramref name="path"/> as read and holds no extract of it that reads (<see cref="Unheld"/>).</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal bool IsUnheld(string path) => _held.Unheld.Contains(path);

    /// <summary>The root of the tree the view is of.</summary>
    internal CodeGraphTreeRoot Root => _read.Root;

    /// <summary>Whether the file at <paramref name="path"/> is generated code whose declarations are left out of the view's links.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal bool IsKeptOut(string path) => _read.Files.TryGetValue(path, out var entry) && KeptOut(entry);

    /// <summary>Whether a file of <paramref name="entry"/> is kept out of the view's links: generated code.</summary>
    private static bool KeptOut(CodeGraphFileEntry entry) => string.Equals(entry.State, CodeFileStates.Generated, StringComparison.Ordinal);

    /// <summary>
    /// The join of the tree's files its link made, where the view is of a tree linked in this run
    /// (<see cref="CodebaseGraphRead.Join"/>): what a kept-out file reads is read against it, the tree not joined again;
    /// <see langword="null"/> for a view read back from the store, which is joined then (<see cref="CodebaseAffectedIndex"/>).
    /// </summary>
    internal CodeFileJoin? Join => _read.Join;

    /// <summary>Whether the declaration <paramref name="id"/> names is a test, or a test type, by the types it is built on (<see cref="CodeGraphLinker.TestsByType"/>).</summary>
    /// <param name="id">A declaration's id, the view's.</param>
    internal bool IsTestByType(string id) => _held.IsTestByType(id);

    /// <summary>The node at <paramref name="line"/> of the file at <paramref name="path"/> as <see cref="AtLine(string, int)"/> finds it, by id, with no card of it made; null where none but the file's own holds it.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="line">A line of that file, from 1.</param>
    internal string? IdAtLine(string path, int line) => _lines.GetOrAdd(path, LineIndexOf).At(line);

    /// <summary>Whether the view holds the node <paramref name="id"/> names - one whose extract it still holds, or a file.</summary>
    /// <param name="id">A node's id.</param>
    public bool Holds(string id) => _held.Holds(id);

    /// <summary>
    /// Whether <paramref name="id"/> names a set of files (<see cref="CodeNodeKinds.Files"/>) - what a walk of its own goes
    /// through between a file and what reads it (<see cref="StepsBySet"/>) - or a set of candidates
    /// (<see cref="IsCandidates"/>): never a node an answer lists.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    public bool IsSet(string id) => _held.KindOf(id) == CodeNodeKinds.Files || IsCandidates(id);

    /// <summary>
    /// Whether <paramref name="id"/> names a node an answer goes through, on the way it came, and never shows: a set of candidates, or one
    /// that stands for others (<see cref="CodeGraphGeneratedMember.StandsForOthers"/>), which is no declaration - what names it names
    /// each it names. It is no hop of its own and takes nothing of a score. The one rule of it, of an answer's steps, a hop's, a
    /// <c>related</c> walk's, a change's impact's, a context pack's and a card's counts.
    /// </summary>
    /// <param name="id">A node's id.</param>
    internal bool IsPassed(string id) => IsCandidates(id) || (_held.KindOf(id) == CodeNodeKinds.Generated && CodeGraphGeneratedMember.StandsForOthers(id));

    /// <summary>
    /// The edges on <paramref name="side"/> of the node <paramref name="passed"/> an answer passes over: its own; and where it is of all a file may give, which leads
    /// to that of each file it loads, those past each such in turn, each gone through once.
    /// </summary>
    /// <param name="passed">The node's id.</param>
    /// <param name="side">The side it is gone on from.</param>
    private IEnumerable<CodeEdge> Past(string passed, GraphSide side)
    {
        var edges = Work.Each(side == GraphSide.Out ? _held.Out(passed) : _held.In(passed));

        return !CodeGraphGeneratedMember.IsGiven(passed) ? edges
            : Walk.Visit([passed], one => one, one => EdgesOf(one).Select(EndOf).Where(CodeGraphGeneratedMember.IsGiven), comparer: StringComparer.Ordinal)
                .SelectMany(EdgesOf).Where(edge => !CodeGraphGeneratedMember.IsGiven(EndOf(edge)));

        IEnumerable<CodeEdge> EdgesOf(string one) => Work.Each(side == GraphSide.Out ? _held.Out(one) : _held.In(one));
        string EndOf(CodeEdge edge) => side == GraphSide.Out ? edge.To : edge.From;
    }

    /// <summary>
    /// Whether an answer may list the node <paramref name="id"/> names: any but one it passes over (<see cref="IsPassed"/>) and a
    /// set of files (<see cref="IsSet"/>), a hop of a walk that names no line to read.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    internal bool IsListed(string id) => !IsSet(id) && !IsPassed(id);

    /// <summary>
    /// Whether the node <paramref name="id"/> names has a line to read: any an answer may list (<see cref="IsListed"/>) but a declaration only
    /// generated code declares, or the compiler itself - a record's own <c>Equals</c> -, which stands in no file.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    internal bool IsWritten(string id) => IsListed(id) && _held.KindOf(id) != CodeNodeKinds.Generated;

    /// <summary>
    /// Whether an answer gives the node <paramref name="step"/> comes to: any it may list, but, of a step to code that names a node
    /// (<see cref="GraphRelations.Naming"/>), one that is written alone (<see cref="IsWritten"/>), for what is told of such code is its lines. An answer goes
    /// through the rest, to what is written that reaches the node by it (<see cref="ThroughMade"/>); and no card counts it. A type a generator builds on one is
    /// told: that it is there.
    /// </summary>
    /// <param name="step">A step of a walk.</param>
    internal bool IsTold(GraphStep step) => GraphRelations.Naming.Contains((step.Side, step.Kind)) ? IsWritten(step.To) : IsListed(step.To);

    /// <summary>
    /// Each step of <paramref name="steps"/> an answer gives (<see cref="IsTold"/>) as it is, and, for one to code only a generator or the compiler makes,
    /// each step to what is written that names that code, through any more of such: saying the first of it, which names the node itself - so a call that
    /// passes through a generator's code to a person's own is told where that person wrote it. Each such declaration is gone through once in all the calls
    /// that share <paramref name="made"/>: linear in the edges to it.
    /// </summary>
    private IEnumerable<GraphStep> ThroughMade(IEnumerable<GraphStep> steps, HashSet<string> made, bool lines = false)
    {
        foreach (var step in steps)
        {
            if (IsTold(step) || !IsListed(step.To))
            {
                yield return step;
                continue;
            }

            var open = new Queue<string>();

            for (var at = step.To; at is not null; at = open.TryDequeue(out var next) ? next : null)
            {
                if (!made.Add(at))
                {
                    continue;
                }

                foreach (var onward in Followed(at, GraphRelations.Naming, into: null, bySet: false, lines: lines))
                {
                    if (IsTold(onward))
                    {
                        yield return onward with { Side = step.Side, Kind = step.Kind, Order = step.Order, Confidence = CodeConfidences.Weaker(step.Confidence, onward.Confidence), Through = step.To };
                    }
                    else
                    {
                        open.Enqueue(onward.To);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The declarations only a generator or the compiler makes that name <paramref name="id"/> by an edge of <paramref name="edges"/>, by id: what an answer says of a
    /// node nothing written reaches, which is not one nothing uses.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="edges">The kinds to follow, each into the node.</param>
    internal IReadOnlyList<GraphCard> MadeNaming(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges)
        => [.. OneDeclaration(id).SelectMany(one => Steps(one, edges)).Where(step => IsListed(step.To) && !IsWritten(step.To)).Select(step => step.To).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(Card)];

    /// <summary>
    /// Whether <paramref name="edge"/> is one an answer that follows <paramref name="kind"/> goes by: one of that kind, or - of
    /// what a type is built on, <c>inherits</c> and <c>implements</c> alike - the one edge a constructor names its type's
    /// initialization by (<see cref="IsPassed"/>), which stands for the constructor's edge of either kind to each type that
    /// initialization is built on. So an answer leaves an initialization by the kind it came to it by, whichever side it came from.
    /// </summary>
    private static bool Follows(CodeEdge edge, string kind)
        => string.Equals(edge.Kind, kind, StringComparison.Ordinal)
            || (kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements && edge.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements && CodeGraphGeneratedMember.IsInitialization(edge.To));

    /// <summary>
    /// Whether <paramref name="id"/> names a set of candidates (<see cref="CodeNodeKinds.Candidates"/>): the declarations a
    /// reference may be, which a walk goes through once between what names them and each of them (<see cref="StepsWalked"/>),
    /// and every other answer goes through as though each were named alone.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    public bool IsCandidates(string id) => _held.KindOf(id) == CodeNodeKinds.Candidates;

    /// <summary>
    /// The id of each set of files that holds the file at <paramref name="path"/>, by its path or another name a project
    /// gives it: the tree's, or one it holds no more, which is told by its path alone to have been in each.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal IReadOnlyCollection<string> SetsHolding(string path) => _holding.Value.Holding(path, NamesOf(path));

    /// <summary>
    /// The files of the set <paramref name="id"/> names, by path: of a view that keeps the join its link made
    /// (<see cref="Join"/>), found by the join's lookups (<see cref="CodeFileJoin.FilesOf"/>), never among every file; of one
    /// read back from the store, of those seen as its pattern may match (<see cref="CodeFilesSeen"/>, every file the view
    /// holds indexed once for the view), each asked once.
    /// </summary>
    /// <param name="id">A set's id, the view's.</param>
    internal IReadOnlyList<string> FilesOf(string id)
    {
        var set = _held.SetOf(id)!.Set!;

        if (Join is { } join)
        {
            return [.. join.FilesOf(set, static (_, _) => { }).Where(path => Holds(CodeGraphIds.FileId(path)))];
        }

        var alone = new CodeFileSets([set]);

        return [.. _seen.Value.MayBeIn(set)
            .Distinct(StringComparer.Ordinal)
            .Where(path => alone.Holding(path, NamesOf(path)).Count > 0)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The names a project gives the file at <paramref name="path"/> besides its path; null where none does, or the view holds no such file.</summary>
    private CodeFileNames? NamesOf(string path) => _held.Symbol(CodeGraphIds.FileId(path))?.Names;

    /// <summary>The card of the node <paramref name="id"/> names; it is a node the view holds.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public GraphCard Card(string id) => _cards.GetOrAdd(id, key => Card(key, null));

    /// <summary>
    /// The card of the node <paramref name="id"/> names as the file at <paramref name="path"/> declares it - its part there,
    /// for a namespace or a partial type spread over files - or null where the view holds no such node in that file.
    /// </summary>
    /// <param name="id">A node's id.</param>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public GraphCard? Part(string id, string path)
        => _held.IsPartIn(id, path) && (_held.Declared(id).Count == 0 || DeclaredIn(id, path) is not null)
            ? Card(id, path)
            : null;

    /// <summary>
    /// How many cards of a node as a file declares it this view has made, each walking the node's callers and callees: the
    /// work an answer is counted by, so a reading that makes a card of every node of a file to find one is seen.
    /// </summary>
    internal long CardsMade => Interlocked.Read(ref _cardsMade);

    private long _cardsMade;

    /// <summary>
    /// How many declarations this view has looked at to find a node's declaration in a file - for a card of it as the file
    /// declares it, for the file's line index - each lookup one: the work a node declared in many files costs each file, so a
    /// reading that looks through every file's declaration of the node for each of its files is seen.
    /// </summary>
    internal long DeclarationsRead => Interlocked.Read(ref _declarationsRead);

    private long _declarationsRead;

    /// <summary>
    /// The first declaration of the node <paramref name="id"/> names in the file at <paramref name="path"/> - the one that
    /// begins first there - or null where the file declares none of it: read from the index made once, one declaration
    /// looked at, however many files declare the node.
    /// </summary>
    private NodeAt? DeclaredIn(string id, string path)
    {
        Interlocked.Increment(ref _declarationsRead);
        return _held.DeclaredIn(id, path);
    }

    /// <summary>
    /// The declarations <paramref name="extract"/>, what the file at <paramref name="path"/> was read alone to declare since this view was made
    /// (<see cref="ICodebaseGraphService.ReadAloneAsync"/>), gives an outline of it: each with the lines and the hash the file has now, in its order.
    /// What reaches one the view holds, and what it reaches, is counted as this view holds it, for a file read alone is bound to nothing; one it
    /// does not hold yet has no count, and the handle the graph gives a node by itself (<see cref="CodeGraphIds.Handles"/>), longer where the view gives that to another.
    /// </summary>
    /// <param name="path">The file, relative to the tree with forward separators.</param>
    /// <param name="extract">What it declares now.</param>
    internal IReadOnlyList<GraphCard> Laid(string path, FileExtract extract)
        => [.. extract.Nodes
            .Where(node => CodeNodeKinds.Extracted.Contains(node.Kind, StringComparer.Ordinal))
            .GroupBy(node => node.Id.Whole(), StringComparer.Ordinal)
            .Select(parts => LaidCard(parts.Key, path, parts.MinBy(part => part.Start)!))
            .OrderBy(card => card.Start)
            .ThenBy(card => card.Id, StringComparer.Ordinal)];

    private GraphCard LaidCard(string id, string path, ExtractNode node)
    {
        var known = _held.Symbol(id);

        return new GraphCard(
            id,
            known?.Handle ?? HandleAlone(id),
            node.Kind,
            node.SubKind,
            node.Signature,
            node.Name,
            node.Qualified.Whole(),
            path,
            node.Start,
            node.End,
            node.BodyStart,
            node.Digest is { } digest ? CodeGraphIds.HashOf(digest) : null,
            node.Summary,
            Generated(path),
            Dynamic: false,
            known is null ? 0 : Counted(id, CallersOnly, HeldBy(id)),
            known is null ? 0 : Counted(id, CalleesOnly, []));
    }

    /// <summary>The handle of a node this view does not hold: as the graph gives one, no shorter than it takes to be no other's here.</summary>
    private string HandleAlone(string id)
    {
        var hash = FileContentHash.OfText(id);
        var length = CodeGraphIds.HandleLength;

        while (length < hash.Length && _held.Handled(hash[..length]) is not null)
        {
            length++;
        }

        return hash[..length];
    }

    /// <summary>The first declaration of the node <paramref name="id"/> names in the file at <paramref name="path"/>; null where that file declares none of it: one looked at, however many files do.</summary>
    /// <param name="id">A node's id.</param>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    internal NodeAt? PartIn(string id, string path) => DeclaredIn(id, path);

    /// <summary>The cards of the node <paramref name="id"/> names, one for each file that declares a part of it, by path.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public IReadOnlyList<GraphCard> Parts(string id)
        => [.. (_held.Symbol(id) is { } symbol ? symbol.Paths : []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(path => Part(id, path)).OfType<GraphCard>()];

    /// <summary>
    /// The card of the node <paramref name="id"/> names as the file at <paramref name="path"/> declares it - a namespace or
    /// a partial type spread over several, by its lines in that file - or as it is declared at all where that file does not.
    /// </summary>
    private GraphCard Card(string id, string? path)
    {
        if (_held.SetOf(id) is { } set)
        {
            return new GraphCard(id, set.Handle, set.Kind, null, string.Empty, set.Set!.Said, set.Set.Said, set.Set.Said, 1, 1, null, null, null, false, false, 0, 0);
        }

        // A set of candidates is named by its members' names, each once - most often the one name they share - and is in no file.
        if (_held.CandidatesOf(id) is { } candidates)
        {
            var named = string.Join(" | ", _held.Out(id).Select(edge => edge.To).Select(_held.Speaking).OfType<NodeAt>().Select(member => member.Node.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            return new GraphCard(id, candidates.Handle, candidates.Kind, null, string.Empty, named, named, string.Empty, 1, 1, null, null, null, false, false, 0, 0);
        }

        // A declaration only generated code declares is named by the id its toolchain gives it, and is in no file.
        if (_held.GeneratedOf(id) is { } generated)
        {
            var named = CodeGraphGeneratedMember.SymbolOf(id);
            return new GraphCard(id, generated.Handle, generated.Kind, null, string.Empty, named, named, string.Empty, 1, 1, null, null, null, true, false, 0, 0);
        }

        Interlocked.Increment(ref _cardsMade);

        var symbol = _held.Symbol(id)!;
        var (where, node) = (path is null ? null : DeclaredIn(id, path)) ?? _held.Speaking(id)!;
        path = where;
        var callers = Counted(id, CallersOnly, HeldBy(id));
        var callees = Counted(id, CalleesOnly, []);
        var (dynamic, dynamicAt) = UnboundIn(symbol.Kind, path, node.Start, node.End);

        return new GraphCard(
            id,
            symbol.Handle,
            symbol.Kind,
            node.SubKind,
            node.Signature,
            node.Name,
            node.Qualified.Whole(),
            path,
            node.Start,
            node.End,
            node.BodyStart,
            node.Digest is { } digest ? CodeGraphIds.HashOf(digest) : null,
            node.Summary,
            Generated(path),
            dynamic,
            callers,
            callees)
        {
            DynamicAt = dynamicAt,

            // The one count a line would be read by as a use there is none of; a card that writes no count asks nothing.
            MayHaveCallers = callers == 0 && callees > 0 && _notBound.Value.MayHide(id, symbol.Kind, node.SubKind, path, node.Name),
        };
    }

    /// <summary>
    /// How many distinct nodes the view holds that one edge of <paramref name="edges"/> reaches from <paramref name="id"/> -
    /// those <see cref="Steps"/> gives, each set of candidates gone through - counted as a card counts them: the node's own
    /// edges looked at, what a set reaches gathered once a view (<see cref="EndsOf"/>), and of the sets it reaches the
    /// largest's ends counted whole and never gone through, each end of the others and each node its own edges reach that
    /// the largest does not hold kept once for this card alone, and nothing kept past it - so the cards of every member of a
    /// set and of everything that names it take work linear in the two, a card that reaches many sets and many nodes of its
    /// own the smaller sets' ends and its own edges, and as many cards each of a hot set and a small one of its own the
    /// small ones, never the hot set's ends for each. What reaches the node through each member it answers
    /// (<see cref="GraphRelations.ReachesThroughAnswered"/>) is counted with it, each such member's ends gathered once a
    /// view and counted as a set's are - so the cards of every member that answers a hot interface member take its callers
    /// once, never once a card. What reaches a type through a member it declares, one of <paramref name="held"/>, is counted with it, but the type's
    /// own members.
    /// </summary>
    private int Counted(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, IReadOnlyList<string> held)
    {
        HashSet<string> own = held.Count == 0 ? [] : [id, .. held];
        var direct = new HashSet<string>(StringComparer.Ordinal);
        var sets = new List<SetEnds>();
        var through = edges.Where(GraphRelations.ReachesThroughAnswered).ToList();

        if (through.Count > 0)
        {
            sets.AddRange(Answered(id, new HashSet<string>(StringComparer.Ordinal)).Select(answered => AnsweredEndsOf(answered.Member, through)));
        }

        foreach (var (at, (side, kind)) in held.Prepend(id).SelectMany(at => edges.Select(edge => (at, edge))))
        {
            foreach (var found in Work.Each(side == GraphSide.Out ? _held.Out(at) : _held.In(at)).Where(found => string.Equals(found.Kind, kind, StringComparison.Ordinal)))
            {
                var end = side == GraphSide.Out ? found.To : found.From;

                if (IsPassed(end))
                {
                    sets.Add(EndsOf(end, side, kind));
                }
                else if (Holds(end) && !own.Contains(end))
                {
                    direct.Add(end);
                }
            }
        }

        if (sets.MaxBy(set => set.Ends.Count) is not { } largest)
        {
            return direct.Count;
        }

        var others = new HashSet<string>(StringComparer.Ordinal);

        foreach (var end in sets.Where(set => !ReferenceEquals(set, largest)).Distinct<SetEnds>(ReferenceEqualityComparer.Instance).SelectMany(set => Work.Each(set.Ends)).Concat(Work.Each(direct)))
        {
            if (!largest.Ends.Contains(end) && !own.Contains(end))
            {
                others.Add(end);
            }
        }

        return largest.Ends.Count - own.Count(largest.Ends.Contains) + others.Count;
    }

    /// <summary>The distinct nodes the view holds on <paramref name="side"/> of the set of candidates, or the type's initialization, <paramref name="set"/> names, by an edge of <paramref name="kind"/>: what names it, or its members - gathered once a view.</summary>
    private SetEnds EndsOf(string set, GraphSide side, string kind)
        => _setEnds.GetOrAdd((set, side, kind), key => new SetEnds(
            Past(key.Set, key.Side).Where(edge => string.Equals(edge.Kind, key.Kind, StringComparison.Ordinal)).Select(edge => key.Side == GraphSide.Out ? edge.To : edge.From).Where(Holds).ToHashSet(StringComparer.Ordinal)));

    /// <summary>
    /// The distinct nodes the view holds that one edge of <paramref name="edges"/> reaches from <paramref name="member"/> -
    /// those <see cref="Steps"/> gives - gathered once a view: what reaches a node that answers it through it, as a card
    /// counts it.
    /// </summary>
    private SetEnds AnsweredEndsOf(string member, IReadOnlyList<(GraphSide Side, string Kind)> edges)
        => _answeredEnds.GetOrAdd(
            (member, string.Join(' ', edges.Select(edge => $"{edge.Side}:{edge.Kind}"))),
            key => new SetEnds(Steps(key.Member, edges).Select(step => step.To).ToHashSet(StringComparer.Ordinal)));

    /// <summary>
    /// Each member <paramref name="id"/> answers (<see cref="GraphRelations.Answers"/>) - one it overrides, an interface
    /// member that dispatches to it - and each one those answer in turn, by distance, with how sure the weakest edge of the
    /// way to it is: the members a call, a use, a name or a test of which reaches it where the code runs. Each member is
    /// gone through once in all the calls that share <paramref name="answering"/>, and given by the first of them alone -
    /// a walk over many nodes follows each answered member's edges once, however many of its nodes answer it - and what
    /// each member answers one edge away is gathered once a view (<see cref="AnswersOf"/>), so a member many answer is
    /// looked at once, never once for each: the work is linear in the edges a member answers another by. Never
    /// <paramref name="id"/> itself.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="answering">The members gone through already, shared by the calls of one answer; added to.</param>
    private List<(string Member, string Confidence)> Answered(string id, HashSet<string> answering)
    {
        var answered = new List<(string Member, string Confidence)>();
        var frontier = new List<(string Member, string Confidence)> { (id, CodeConfidences.Exact) };
        answering.Add(id);

        while (frontier.Count > 0)
        {
            var next = new List<(string Member, string Confidence)>();

            foreach (var (from, confidence) in frontier)
            {
                foreach (var step in AnswersOf(from))
                {
                    if (answering.Add(step.To))
                    {
                        var way = (step.To, CodeConfidences.Weaker(confidence, step.Confidence));
                        answered.Add(way);
                        next.Add(way);
                    }
                }
            }

            frontier = next;
        }

        return answered;
    }

    /// <summary>
    /// What <paramref name="id"/> answers one edge away (<see cref="GraphRelations.Answers"/>), as <see cref="Steps"/> gives
    /// it - gathered once a view, so the edges of a member many others answer, a hot interface member's every caller among
    /// them, are looked at once.
    /// </summary>
    private IReadOnlyList<GraphStep> AnswersOf(string id) => _answers.GetOrAdd(id, key => Steps(key, GraphRelations.Answers));

    /// <summary>
    /// The steps of <paramref name="edges"/> that reach a member through what it answers
    /// (<see cref="GraphRelations.ReachesThroughAnswered"/>), followed from each member <paramref name="id"/> answers
    /// (<see cref="Answered"/>) as <see cref="Followed"/> follows them: each saying the member it came through, as sure as
    /// the weaker of the way to that member and its own edge, in the order <paramref name="edges"/> names them.
    /// </summary>
    private IEnumerable<GraphStep> ThroughAnswered(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, string? into, bool bySet, bool byCandidates, HashSet<string> answering, bool lines = false)
    {
        var through = edges.Select((edge, order) => (Edge: edge, Order: order)).Where(edge => GraphRelations.ReachesThroughAnswered(edge.Edge)).ToList();

        if (through.Count == 0)
        {
            return [];
        }

        IReadOnlyList<(GraphSide Side, string Kind)> followed = [.. through.Select(edge => edge.Edge)];

        return Answered(id, answering).SelectMany(answered => Followed(answered.Member, followed, into, bySet, byCandidates, lines: lines)
            .Select(step => step with
            {
                Confidence = CodeConfidences.Weaker(answered.Confidence, step.Confidence),
                Order = through[step.Order].Order,
                Through = answered.Member,
            }));
    }

    /// <summary>The members the type <paramref name="id"/> declares itself, a type inside it among them, by id; none for any other node.</summary>
    /// <param name="id">A node's id, the view's.</param>
    internal IReadOnlyList<string> HeldBy(string id)
        => KindOfNode(id) == CodeNodeKinds.Type
            ? [.. Work.Each(_held.Out(id)).Where(edge => string.Equals(edge.Kind, CodeEdgeKinds.Contains, StringComparison.Ordinal) && Holds(edge.To)).Select(edge => edge.To).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>Whether the node <paramref name="id"/> names is a test: its file marks it one, its type's or its macro's making does, or it exercises a member as one.</summary>
    /// <param name="id">A node's id, the view's.</param>
    internal bool IsTest(string id)
        => PartsOf(id).Any(part => part.Node.Test || (part.Node.TestByType && IsTestByType(id))) || _held.Out(id).Any(edge => string.Equals(edge.Kind, CodeEdgeKinds.Tests, StringComparison.Ordinal));

    /// <summary>
    /// The steps of <paramref name="edges"/> that reach a type of <paramref name="of"/> through a member it declares (<see cref="HeldBy"/>), each saying that
    /// member, none from the type's own members; and, where <paramref name="edges"/> hold what tests a node, each test that makes a value of the type.
    /// Linear in the edges of the members.
    /// </summary>
    private IEnumerable<GraphStep> ThroughHeld(IReadOnlyList<string> of, IReadOnlyList<(GraphSide Side, string Kind)> edges, bool walked, bool lines = false)
    {
        var held = of.SelectMany(HeldBy).Distinct(StringComparer.Ordinal).ToList();
        var own = held.Concat(of).ToHashSet(StringComparer.Ordinal);
        var tests = edges.Index().Where(edge => edge.Item is (GraphSide.In, CodeEdgeKinds.Tests)).Select(edge => (int?)edge.Index).FirstOrDefault();

        return held.SelectMany(member => Followed(member, edges, into: null, bySet: walked, byCandidates: walked, passing: walked, lines).Select(step => step with { Through = member }))
            .Where(step => !own.Contains(step.To))
            .Concat(tests is not { } order ? [] : of.SelectMany(type => Followed(type, Makers, into: null, bySet: walked, byCandidates: walked, passing: walked, lines))
                .Where(step => IsTest(step.To))
                .Select(step => step with { Kind = CodeEdgeKinds.Tests, Order = order }));
    }

    /// <summary>What one side of a set of candidates reaches, as a card counts through it.</summary>
    /// <param name="Ends">The distinct nodes the view holds on that side: what names it, or its members.</param>
    private sealed record SetEnds(HashSet<string> Ends);

    /// <summary>The edges of the node <paramref name="id"/> names - and of every other part of its declaration - grouped by kind as the <c>node</c> operation gives them, each a card.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public GraphEdges Edges(string id)
    {
        var of = OneDeclaration(id);

        // Each kind and side a group of its own, those of one group one after another, as the node operation lists them, but what it names or takes in, given once however many ways it does -
        // what names a member reaching it through each member it answers too.
        IReadOnlyList<GraphEdge> Group(IReadOnlyList<(GraphSide Side, string Kind)> edges) => [.. edges.SelectMany(edge => Reached(of, [edge]))];

        // What calls or makes it is one group, each once: a constructor's caller makes its type too.

        return new GraphEdges(
            Reached(of, CallersOnly, throughHeld: true),
            Group(GraphRelations.Edges(GraphRelations.Callees)),
            Group(GraphRelations.Edges(GraphRelations.Bases)),
            Group(GraphRelations.Edges(GraphRelations.Derived)),
            Group(GraphRelations.Edges(GraphRelations.Implementations)),
            Group(Overriding),
            Reached(of, [(GraphSide.Out, CodeEdgeKinds.References), (GraphSide.Out, CodeEdgeKinds.Instantiates)]),
            Group(GraphRelations.Edges(GraphRelations.Uses)),
            Group(GraphRelations.Edges(GraphRelations.Reads)),
            Reached(of, [(GraphSide.Out, CodeEdgeKinds.Imports), (GraphSide.Out, CodeEdgeKinds.ProjectReference), (GraphSide.Out, CodeEdgeKinds.Includes)]),
            [.. of.Where(part => part != id).Select(part => new GraphEdge(Card(part), CodeConfidences.Exact))]);
    }

    /// <summary>What makes a node: a call of a type, an element of a component.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Makers = [(GraphSide.In, CodeEdgeKinds.Instantiates)];

    /// <summary>A node's overrides both ways: what it overrides, and what overrides it.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Overriding = [.. GraphRelations.Edges(GraphRelations.Overrides), .. GraphRelations.Edges(GraphRelations.OverriddenBy)];

    /// <summary>What names a node by its kind without making it: a type mention, a test of a value's kind.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Referrers = [(GraphSide.In, CodeEdgeKinds.References)];

    /// <summary>
    /// Each way a place decides that the definers' own edges reach (<see cref="SitesOf"/>), with the edges that reach it - a
    /// relation's own where one walks them (<see cref="GraphRelations.Edges"/>), the <c>node</c> operation's groups' else.
    /// </summary>
    private static readonly IReadOnlyList<(string How, IReadOnlyList<(GraphSide Side, string Kind)> Edges)> Deciding =
    [
        (GraphSiteHows.Calls, [(GraphSide.In, CodeEdgeKinds.Calls)]),
        (GraphSiteHows.Uses, GraphRelations.Edges(GraphRelations.Users)),
        (GraphSiteHows.Instantiates, Makers),
        (GraphSiteHows.References, Referrers),
        (GraphSiteHows.Inherits, GraphRelations.Edges(GraphRelations.Derived)),
        (GraphSiteHows.Implements, GraphRelations.Edges(GraphRelations.Implementations)),
        (GraphSiteHows.Overrides, Overriding),
    ];

    /// <summary>
    /// What decides of a <c>sites</c> ask's data beside its definers: one hop off each definer's own edges - every other part
    /// of its declaration walked as the definer itself - each way of deciding a group (<see cref="GraphSiteHows"/>): what
    /// calls it, uses it, makes it, names it by its kind - a type mention, an <c>isinstance</c>, an <c>instanceof</c>, a
    /// <c>catch</c> - inherits it or mixes it in, implements it or answers it for a type through its dispatches, overrides it
    /// or is overridden by it - and what reaches a definer through each member it answers, the callers its card counts through
    /// an interface member among them (<see cref="Reached"/>, the one rule of a hop, the <c>node</c> operation's too); each node
    /// a group reaches once, with the surest confidence of the edges that reach it. No reached node's own edges are walked, so
    /// a hub is listed and never gone through.
    /// </summary>
    /// <param name="definers">The definers, by id, the view's.</param>
    public IReadOnlyList<GraphSiteGroup> SitesOf(IReadOnlyList<string> definers)
    {
        ArgumentNullException.ThrowIfNull(definers);

        var of = definers.SelectMany(OneDeclaration).Distinct(StringComparer.Ordinal).ToList();

        return [.. Deciding.Select(how => new GraphSiteGroup(how.How, Reached(of, how.Edges)))];
    }

    /// <summary>
    /// The nodes one edge of <paramref name="edges"/> reaches from any of <paramref name="of"/>, each once, as sure as the
    /// steps that reach it make it (<see cref="Merged"/>): the one grouping of what a walk of one hop reaches, the
    /// <c>node</c> operation's and a <c>sites</c> answer's - with what reaches one of them through each member it answers
    /// (<see cref="ThroughAnswered"/>), after its own, as a card counts it, and, where <paramref name="throughHeld"/>, through each member a type of them
    /// declares (<see cref="ThroughHeld"/>). Code that names one of them is told where it is written alone (<see cref="IsTold"/>).
    /// </summary>
    private IReadOnlyList<GraphEdge> Reached(IReadOnlyList<string> of, IReadOnlyList<(GraphSide Side, string Kind)> edges, bool throughHeld = false)
    {
        var answering = new HashSet<string>(of, StringComparer.Ordinal);

        return [.. ThroughMade(
                of.SelectMany(one => Steps(one, edges))
                    .Concat(of.SelectMany(one => ThroughAnswered(one, edges, into: null, bySet: false, byCandidates: false, answering)))
                    .Concat(throughHeld ? ThroughHeld(of, edges, walked: false) : []),
                new HashSet<string>(StringComparer.Ordinal))
            .Where(IsTold)
            .GroupBy(step => step.To, StringComparer.Ordinal)
            .Select(alike =>
            {
                var (confidence, _, by) = Merged(alike);
                return new GraphEdge(Card(alike.Key), confidence) { Through = by is null ? null : Card(by) };
            })];
    }

    /// <summary>
    /// How sure the steps that reach one node make it, as every answer says it: the surest of their confidences - those of
    /// one kind merged so, and the kinds with them - so a node an edge sure of it reaches is sure however many sets of
    /// candidates reach it too, and is of <c>candidates</c> only where every way to it is; and whether every one of them is
    /// recall (<see cref="CodeEdgeKinds.Recall"/>), which is never a doubt; and the member it is reached through
    /// (<see cref="GraphStep.Through"/>) where every step is so - the first of them by id - null where one reaches it from
    /// the node itself. The one rule of it, a hop's (<see cref="Reached"/>) and a walk's (<see cref="Related"/>).
    /// </summary>
    /// <param name="steps">The steps that reach the node, one or more.</param>
    private static (string Confidence, bool Recall, string? Through) Merged(IEnumerable<GraphStep> steps)
    {
        var (confidence, recall, through, itself) = ((string?)null, true, (string?)null, false);

        foreach (var step in steps)
        {
            confidence = confidence is null ? step.Confidence : CodeConfidences.Surer(confidence, step.Confidence);
            recall &= CodeEdgeKinds.Recall(step.Kind);

            if (step.Through is not { } by)
            {
                itself = true;
            }
            else if (through is null || string.CompareOrdinal(by, through) < 0)
            {
                through = by;
            }
        }

        return (confidence ?? throw new ArgumentException("A node is reached by one step or more.", nameof(steps)), recall, itself ? null : through);
    }

    /// <summary>
    /// The nodes reached from <paramref name="id"/> - and every other part of its declaration, a part walked as the node
    /// itself, but where the relation walks to the parts (<see cref="GraphRelations.WalksPartsAsOne"/>) - over
    /// <paramref name="relation"/> to <paramref name="depth"/>, by distance, each edge into the kind of node the relation
    /// enters alone (<see cref="GraphRelations.Into"/>). Every node reached is gone through, whatever edges it has: the walk
    /// knows each node it reached and never reaches it again, so it is linear in the edges it follows, its cycles among
    /// them, and ends where a hop reaches nothing new, however deep it was asked to go. A set of files, and a node an answer
    /// passes over (<see cref="IsPassed"/>), is no hop of its own, and is gone through once for each kind of edge it is come to by, by the first node that comes to it. What names a member
    /// reaches it through each member it answers too (<see cref="ThroughAnswered"/>), each answered member gone through
    /// once a walk; and what calls, tests, reads or writes a member the type asked about declares reaches the type (<see cref="GraphRelations.ReachesThroughHeld"/>).
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="relation">What to follow: one of <see cref="GraphRelations.All"/>.</param>
    /// <param name="depth">How many hops, from 1.</param>
    public IReadOnlyList<GraphReached> Related(string id, string relation, int depth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(depth, 1);

        var edges = GraphRelations.Edges(relation);
        var into = GraphRelations.Into(relation);
        var of = GraphRelations.WalksPartsAsOne(relation) ? OneDeclaration(id) : [id];
        var seen = new HashSet<string>(StringComparer.Ordinal) { id };
        seen.UnionWith(of);
        var sets = new HashSet<(string Id, string Kind)>();
        var answering = new HashSet<string>(StringComparer.Ordinal);
        var reached = new List<GraphReached>();
        var frontier = new List<string>(of);

        var held = GraphRelations.ReachesThroughHeld(relation) ? ThroughHeld(of, edges, walked: true).ToList() : [];
        var made = new HashSet<string>(StringComparer.Ordinal);

        for (var hop = 1; hop <= depth && frontier.Count > 0; hop++)
        {
            var next = new List<string>();

            foreach (var from in frontier)
            {
                Work.Step();

                // What reaches it through a member it declares is a hop from the type itself, of its first part once.
                foreach (var steps in ThroughMade(StepsPassing(from, edges, into).Concat(ThroughAnswered(from, edges, into, bySet: true, byCandidates: true, answering)).Concat(hop == 1 && from == of[0] ? held : []).SelectMany(Through), made).GroupBy(step => step.To, StringComparer.Ordinal).OrderBy(alike => alike.Key, StringComparer.Ordinal))
                {
                    Work.Step();
                    var to = steps.Key;

                    if (!seen.Add(to))
                    {
                        continue;
                    }

                    // A step through a set of candidates beside an edge sure of the node leaves it sure; a use is recall, never
                    // a doubt: its candidates leave the walk as sure as it was.
                    var (confidence, recall, by) = Merged(steps);
                    reached.Add(new GraphReached(Card(to), hop)
                    {
                        Candidates = !recall && CodeConfidences.Unsure(confidence),
                        Through = by is null ? null : Card(by),
                    });

                    next.Add(to);
                }
            }

            frontier = next;
        }

        return reached;

        // To the files in a set, from what reads it; and, from a file in it, to what does. To what a node passed over - a set
        // of candidates, a type's initialization - names from what names it, and from what it names to what does - on the way
        // it came, as sure as the less sure of its two edges - each through the member the step came through, where it came so.
        IEnumerable<GraphStep> Through(GraphStep step)
            => IsListed(step.To) ? [step]
                : !sets.Add((step.To, step.Kind)) ? []
                : IsPassed(step.To) ? StepsPassing(step.To, [(step.Side, step.Kind)], into).Select(onward => onward with { Confidence = CodeConfidences.Weaker(step.Confidence, onward.Confidence), Through = step.Through }).SelectMany(Through)
                : step.Side == GraphSide.Out ? FilesOf(step.To).Select(path => step with { To = CodeGraphIds.FileId(path) })
                : StepsBySet(step.To, edges).Select(onward => onward with { Through = step.Through });
    }

    /// <summary>
    /// Each node the view holds that one edge of <paramref name="edges"/> reaches from <paramref name="id"/>, once for each
    /// kind and side it is reached by, with the surest confidence of the edges that reach it so - by id, then by the order
    /// <paramref name="edges"/> names them; where <paramref name="into"/> is given, only by an edge whose target is of that
    /// kind within a kind. A set of files is gone through: what reads a set a file is in reads the file, and what reads a
    /// set reads each file in it; and so is a set of candidates: what names it names each member, as sure as its edge.
    /// </summary>
    /// <param name="id">A node's id, the view's - or, for what reads or takes in its sets, the id of a file it holds no more.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    /// <param name="into">The kind within a kind each edge's target must be (<see cref="GraphRelations.Into"/>); null for any.</param>
    public IReadOnlyList<GraphStep> Steps(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, string? into = null)
        => Followed(id, edges, into, bySet: false);

    /// <summary>
    /// <see cref="Steps"/> for a walk that goes through many nodes: a set of files is a node of its own
    /// (<see cref="IsSet"/>), reached from each file in it - as what contains the file - and gone through once, so the walk
    /// follows an edge for each file and one for each reader, never one for each reader of each file. A set of candidates
    /// is gone through as <see cref="Steps"/> goes through it.
    /// </summary>
    /// <param name="id">A node's id, the view's, a set's among them - or the id of a file it holds no more.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    internal IReadOnlyList<GraphStep> StepsBySet(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges) => Followed(id, edges, into: null, bySet: true);

    /// <summary>
    /// <see cref="StepsBySet"/> for a walk that goes through many nodes and keeps a set of candidates a node of its own too
    /// (<see cref="IsCandidates"/>): reached from what names it and from each member, and gone through once - so the walk
    /// follows an edge for each reference and one for each member, never one for each reference of each member.
    /// </summary>
    /// <param name="id">A node's id, the view's, a set's among them - or the id of a file it holds no more.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    /// <param name="lines">Whether each step says the lines of the edges it is (<see cref="GraphStep.Lines"/>).</param>
    internal IReadOnlyList<GraphStep> StepsWalked(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, bool lines = false) => Followed(id, edges, into: null, bySet: true, byCandidates: true, lines: lines);

    /// <summary>
    /// <see cref="StepsWalked"/> for an answer's walk, which passes over a type's initialization as over a set of candidates
    /// (<see cref="IsPassed"/>), each a node of its own here that the walk goes on from by the side and the kind it came by: an
    /// initialization is reached by <c>inherits</c> and by <c>implements</c> alike, as its constructors are built on what it is (<see cref="Follows"/>).
    /// </summary>
    /// <param name="id">A node's id, the view's, a set's among them - or the id of a file it holds no more.</param>
    /// <param name="edges">The kinds to follow, each with the side it is followed from.</param>
    /// <param name="into">The kind within a kind each edge's target must be (<see cref="GraphRelations.Into"/>); null for any.</param>
    internal IReadOnlyList<GraphStep> StepsPassing(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, string? into = null) => Followed(id, edges, into, bySet: true, byCandidates: true, passing: true);

    /// <summary>Each file the file <paramref name="id"/> names imports, each step with the lines of the imports that reach it.</summary>
    /// <param name="id">A file's id, the view's.</param>
    internal IReadOnlyList<GraphStep> ImportsOf(string id) => Followed(id, [(GraphSide.Out, CodeEdgeKinds.Imports)], into: null, bySet: false, lines: true);

    /// <summary>
    /// What <see cref="Steps"/>, <see cref="StepsBySet"/>, <see cref="StepsWalked"/> and <see cref="StepsPassing"/> give: each edge of the node looked
    /// at, and each one through its sets, a counted step (<see cref="Work.Each{T}"/>) - a set of candidates a node of its own
    /// where <paramref name="byCandidates"/>, else gone through on the way it was come to; an edge to a type's initialization
    /// standing for each kind of what a type is built on where <paramref name="passing"/>, or where none is a node here.
    /// </summary>
    private IReadOnlyList<GraphStep> Followed(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, string? into, bool bySet, bool byCandidates = false, bool passing = false, bool lines = false)
    {
        ArgumentNullException.ThrowIfNull(edges);

        passing |= !bySet;

        // Its edges of a side are asked of the graph once, however many kinds are followed from it, and most nodes have none of most kinds.
        IEnumerable<CodeEdge>? leaving = null;
        IEnumerable<CodeEdge>? reaching = null;
        List<(string To, GraphSide Side, string Kind, string Confidence, int Line, int Order)>? taken = null;

        for (var order = 0; order < edges.Count; order++)
        {
            var edge = edges[order];

            foreach (var found in edge.Side == GraphSide.Out ? leaving ??= _held.Out(id) : reaching ??= _held.In(id))
            {
                Work.Step();

                if (!Goes(found, edge.Kind))
                {
                    continue;
                }

                foreach (var one in Through(found, edge))
                {
                    if (into is null || IsCandidates(one.To) || string.Equals(SubKindOf(one.To), into, StringComparison.Ordinal))
                    {
                        foreach (var to in Ends(edge.Side == GraphSide.Out ? one.To : one.From, bySet))
                        {
                            Take(to, edge.Side, edge.Kind, one.Confidence, one.Line, order);
                        }
                    }
                }
            }

            foreach (var found in Work.Each(OfSets(id, edge, bySet)))
            {
                Take(found.To, edge.Side, found.Kind, found.Confidence, found.Line, order);
            }
        }

        if (taken is null)
        {
            return [];
        }

        return [.. taken
            .GroupBy(step => (step.To, step.Side, step.Kind, step.Order))
            .Select(group => new GraphStep(group.Key.To, group.Key.Side, group.Key.Kind, group.Select(step => step.Confidence).Aggregate(CodeConfidences.Surer)) { Order = group.Key.Order, Lines = lines ? [.. group.Select(step => step.Line)] : [] })
            .OrderBy(step => step.To, StringComparer.Ordinal)
            .ThenBy(step => step.Order)];

        // One step on, where its end is a node this walk takes one for.
        void Take(string to, GraphSide side, string kind, string confidence, int line, int order)
        {
            if (Holds(to) || _held.KindOf(to) is var of && (of == CodeNodeKinds.Generated || (bySet && of == CodeNodeKinds.Files)) || (byCandidates && IsCandidates(to)))
            {
                (taken ??= []).Add((to, side, kind, confidence, line, order));
            }
        }

        // An edge to or from a set of candidates, where it is no node here, as each edge it stands for: what names the set
        // names each member, as sure as its edge to the set, for the set's own edges are exact; and so one to or from a type's
        // initialization, but on a walk of sets, which goes through it as through the node it is.
        IEnumerable<(string From, string To, string Confidence, int Line)> Through(CodeEdge found, (GraphSide Side, string Kind) edge)
        {
            var end = edge.Side == GraphSide.Out ? found.To : found.From;

            if (byCandidates || !(bySet ? IsCandidates(end) : IsPassed(end)))
            {
                return [(found.From, found.To, found.Confidence, found.Line)];
            }

            return edge.Side == GraphSide.Out
                ? Past(end, GraphSide.Out).Where(member => Goes(member, edge.Kind)).Select(member => (found.From, member.To, found.Confidence, found.Line))
                : Past(end, GraphSide.In).Where(named => Goes(named, edge.Kind)).Select(named => (named.From, found.To, named.Confidence, named.Line));
        }

        bool Goes(CodeEdge found, string kind) => passing ? Follows(found, kind) : string.Equals(found.Kind, kind, StringComparison.Ordinal);
    }

    /// <summary>What an edge that ends at <paramref name="id"/> reaches: it, or - where it is a set of files and <paramref name="bySet"/> does not take one as a node - each file in it.</summary>
    private IEnumerable<string> Ends(string id, bool bySet)
        => bySet || _held.KindOf(id) != CodeNodeKinds.Files ? [id] : FilesOf(id).Select(CodeGraphIds.FileId);

    /// <summary>
    /// What an <paramref name="edge"/> of a file reaches by the sets of files the file <paramref name="id"/> is in: each
    /// set one of its kind enters, as what contains the file, where <paramref name="bySet"/> takes a set as a node; else
    /// what each such edge leaves.
    /// </summary>
    private IEnumerable<(string To, string Kind, string Confidence, int Line)> OfSets(string id, (GraphSide Side, string Kind) edge, bool bySet)
    {
        if (edge is not (GraphSide.In, CodeEdgeKinds.Reads or CodeEdgeKinds.Includes or CodeEdgeKinds.Imports) || CodeGraphIds.PathOf(id) is not { } path)
        {
            return [];
        }

        return SetsHolding(path)
            .Select(set => (Set: set, Edges: _intoSets.Value[(set, edge.Kind)]))
            .SelectMany(held => bySet
                ? held.Edges.Take(1).Select(_ => (held.Set, CodeEdgeKinds.Contains, CodeConfidences.Exact, 0))
                : held.Edges.Select(found => (found.From, edge.Kind, found.Confidence, found.Line)));
    }

    /// <summary>
    /// How the reading of the node <paramref name="id"/> compares the names the file at <paramref name="path"/> declares
    /// (<see cref="ICodeGraphExtractor.NameCaseOf"/>): each as it is written where no reading of its language is this build's.
    /// </summary>
    private static NameCase NameCaseOf(string id, string path)
        => CodeGraphExtractors.OfThisBuild.Find(CodeGraphIds.Scheme(id))?.NameCaseOf(path) ?? NameCase.Exact;

    /// <summary>
    /// The nodes <paramref name="symbol"/> names in another case, of a language that compares some name by a fold
    /// (<see cref="NameCase.IgnoresAny"/>): asked by name as a file's declarations are (<see cref="FileDeclarations"/>, the one owner
    /// of which of them a name in another case names), of the files that declare one whose name every fold makes of alike alone.
    /// </summary>
    private List<GraphCard> Folded(string symbol)
    {
        var key = FileDeclarations.KeyOf(symbol);
        var files = _held.Like(_ => false, name => FileDeclarations.KeyOf(name) == key).Where(IsFolded).Select(named => named.Path).Distinct(StringComparer.Ordinal);

        return new FileDeclarations(
            this,
            [.. files.SelectMany(path => InFile(path).Select(id => NamedIn(id, path)).Where(named => IsFolded(named) && _held.Speaking(named.Id)!.Path == path))
                .Select(named => Card(named.Id)).OrderBy(card => card.Id, StringComparer.Ordinal)]).Alike(symbol);

        static bool IsFolded(GraphNamed named) => CodeNodeKinds.Declarations.Contains(named.Kind, StringComparer.Ordinal) && NameCaseOf(named.Id, named.Path).IgnoresAny;
    }

    /// <summary>
    /// Whether <paramref name="card"/>'s name is compared by its reading's fold (<see cref="NameCase.IgnoresCaseOf"/>): read by
    /// its kind, the kind within it and the scope its declaration in its file says it stands in - its declaration read only of a
    /// reading that folds some name.
    /// </summary>
    private bool Folds(GraphCard card, NameCase names)
        => names.IgnoresAny && names.IgnoresCaseOf(card.Kind, card.SubKind, (DeclaredIn(card.Id, card.Path) ?? _held.Speaking(card.Id))?.Node.Scope?.Whole());

    /// <summary>The declarations of the file at <paramref name="path"/>, each with its span and hash, bodies left out; null where the view holds no such file.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IReadOnlyList<GraphCard>? OutlineFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!_read.Files.ContainsKey(path))
        {
            return null;
        }

        return [.. OutlinedIn(path, CodeNodeKinds.Extracted).Select(id => Card(id, path))];
    }

    /// <summary>The nodes of <paramref name="kinds"/> the file at <paramref name="path"/> declares, by id, in the order an outline of it gives them, no card made; none where the view holds no such file.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="kinds">The kinds (<see cref="CodeNodeKinds"/>).</param>
    internal IEnumerable<string> OutlinedIn(string path, IReadOnlyList<string> kinds)
        => InFile(path)
            .Where(id => _held.Symbol(id) is { } symbol && kinds.Contains(symbol.Kind, StringComparer.Ordinal))
            .Select(id => (Id: id, At: DeclaredIn(id, path) ?? _held.Speaking(id)!))
            .Where(one => one.At.Path == path)
            .OrderBy(one => one.At.Node.Start)
            .ThenBy(one => one.Id, StringComparer.Ordinal)
            .Select(one => one.Id);

    /// <summary>
    /// What the file the view holds at <paramref name="path"/> declares - its types, members and sections, in their order - to be
    /// asked by name (<see cref="FileDeclarations.Named"/>); null where the view holds no such file.
    /// </summary>
    /// <param name="path">The path the view holds the file at (<see cref="HeldPath(string, StringComparison)"/>).</param>
    public FileDeclarations? DeclarationsOf(string path)
        => OutlineFile(path) is { } outlined ? new FileDeclarations(this, [.. outlined.Where(card => CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal))]) : null;

    /// <summary>
    /// The declarations of one file, read once and asked by name: the one owner of which of them a written symbol names, for
    /// the class closure's check of a deleted site and the context pack's seeds of a class's sites.
    /// </summary>
    public sealed class FileDeclarations
    {
        private readonly CodebaseGraphQueries _queries;
        private readonly ILookup<string, int> _byId;
        /// <summary>The declarations by what every fold makes of their plain last names alike (<see cref="NameCase.Key"/>), each with its plain spelling.</summary>
        private readonly ILookup<string, (int At, string Written, bool Setter)> _byName;

        /// <summary>Each declaration's plain spelling in parts, each part with the fold it is compared by - null where it is compared as written (<see cref="Parted"/>) - by its place.</summary>
        private readonly (int End, NameCase? Folding)[][] _parts;

        internal FileDeclarations(CodebaseGraphQueries queries, IReadOnlyList<GraphCard> cards)
        {
            _queries = queries;
            Cards = cards;

            var places = Enumerable.Range(0, cards.Count).ToList();
            var plain = places.Select(at => PlainOf(cards[at].Qualified)).ToList();
            _byId = places.ToLookup(at => cards[at].Id, StringComparer.Ordinal);
            _byName = places.ToLookup(at => NameCase.Key(plain[at].Name), at => (at, plain[at].Written, plain[at].Setter), StringComparer.Ordinal);
            _parts = Parted(cards, [.. plain.Select(card => card.Written)], [.. cards.Select(CaseOf)]);
        }

        /// <summary>
        /// How <paramref name="card"/>'s reading compares the names its file declares (<see cref="ICodeGraphExtractor.NameCaseOf"/>), and
        /// whether its own name is compared by the fold (<see cref="Folds"/>).
        /// </summary>
        private (NameCase Names, bool Own) CaseOf(GraphCard card)
        {
            var names = NameCaseOf(card.Id, card.Path);
            return (names, _queries.Folds(card, names));
        }

        /// <summary>
        /// Each declaration's plain spelling (<paramref name="written"/>) in parts, each compared by the rule of the declaration it
        /// names (<see cref="NameCase"/>): its last part by its own kind's - PHP's constant and property as written, its class and
        /// method by the letters A to Z alone in any case - and each part before it by the declaration that part names, the one of
        /// the file spelt so, or, where the file declares none, a namespace of the declaration's language - so a PHP constant's class
        /// is named by the letters A to Z alone in any case and the constant only as written. Each part ends where a place of the spelling begins or before the dot it begins after. Each
        /// declaration's parts are those of the one of its own file that holds it and its own, read once a declaration - so the
        /// cards may be of many files, as every folded node of a view is (<see cref="NamedBy"/>).
        /// </summary>
        /// <param name="cards">The declarations.</param>
        /// <param name="written">Each one's plain spelling.</param>
        /// <param name="cases">Each one's reading's rule of its file, and whether its own name is compared by it (<see cref="CaseOf"/>).</param>
        private static (int End, NameCase? Folding)[][] Parted(IReadOnlyList<GraphCard> cards, IReadOnlyList<string> written, IReadOnlyList<(NameCase Names, bool Own)> cases)
        {
            var parts = new (int End, NameCase? Folding)[]?[cards.Count];
            var spelt = new Dictionary<(string Path, string Written), int>();

            for (var at = 0; at < cards.Count; at++)
            {
                spelt.TryAdd((cards[at].Path, written[at]), at);
            }

            var waiting = new Stack<int>();

            for (var first = 0; first < cards.Count; first++)
            {
                // The declarations that hold this one and are not parted yet, nearest last, each parted after what holds it.
                for (var at = first; at >= 0 && parts[at] is null; at = HolderOf(at))
                {
                    waiting.Push(at);
                }

                while (waiting.TryPop(out var at))
                {
                    var (names, folds) = cases[at];
                    var own = folds ? names : null;
                    var holder = HolderOf(at);
                    var scope = written[at].Length - CodeKeyPaths.Last(written[at]).Length;

                    parts[at] = holder >= 0 ? [.. parts[holder]!, (written[at].Length, own)]
                        : scope > 0 ? [(scope, names.IgnoresCaseOf(CodeNodeKinds.Namespace, null, null) ? names : null), (written[at].Length, own)]
                        : [(written[at].Length, own)];
                }
            }

            return [.. parts.Select(part => part!)];

            // The declaration of the file whose plain spelling is this one's before its last part, and which it begins with; -1 where none is.
            int HolderOf(int at)
            {
                var scope = written[at].Length - CodeKeyPaths.Last(written[at]).Length;
                var holder = scope > 0 && spelt.TryGetValue((cards[at].Path, written[at][..scope].TrimEnd('.')), out var found) && found != at ? found : -1;

                return holder >= 0 && written[at].StartsWith(written[holder], StringComparison.Ordinal) && written[holder].Length < written[at].Length ? holder : -1;
            }
        }

        /// <summary>What every fold makes of the plain last name of <paramref name="name"/>, a qualified name or one as it is asked, alike (<see cref="NameCase.Key"/>).</summary>
        internal static string KeyOf(string name) => NameCase.Key(PlainOf(name).Name);

        /// <summary>The file's declarations, in their order.</summary>
        public IReadOnlyList<GraphCard> Cards { get; }

        /// <summary>
        /// Those of the file's declarations <paramref name="symbol"/> names, in their order; none where it names none of them.
        /// It is read by the rules every written name is (<see cref="NamedBy"/>: a node's id, a name, a name with some of its
        /// scopes and its language's own separators, a key path in any spelling), white space round it left out; where those
        /// find none of them, without its parameters (<see cref="SymbolNamed"/>); and, last, as a source may write what the
        /// graph spells otherwise: without the type arguments and the count of type parameters of its places, a setter by its
        /// name without its <c>=</c> - one way: a written <c>current</c> names the setter <c>current=</c> beside its getter, a
        /// written <c>current=</c> the setter alone - and an operator whatever white space stands before its sign - and a declaration its language compares
        /// the name of by a fold (<see cref="NameCase"/>), PHP's class, function or method by the letters A to Z alone in any case.
        /// </summary>
        /// <param name="symbol">A symbol, as a person or an agent wrote it.</param>
        public IReadOnlyList<GraphCard> Named(string symbol)
        {
            ArgumentNullException.ThrowIfNull(symbol);

            var written = symbol.Trim();
            var name = SymbolNamed(written);

            return written.Length == 0 ? []
                : Found(written) is { Count: > 0 } found ? found
                : name != written && Found(name) is { Count: > 0 } bare ? bare
                : Alike(name);
        }

        /// <summary>The file's declarations the one reading of a written name finds.</summary>
        private List<GraphCard> Found(string name)
        {
            var (exact, named) = _queries.Naming(name);

            return InOrder((exact is not null ? [exact.Id] : named.SelectMany(rule => rule.Ids)).Distinct(StringComparer.Ordinal).SelectMany(id => _byId[id]));
        }

        /// <summary>
        /// The file's declarations whose qualified name, each spelt as plainly as <paramref name="name"/>, is it or ends with it
        /// where one of its places begins - its runs between the marks that part places and the name's, a dot or a bracket that
        /// opens one (<see cref="Parting"/>), one for one from the last, the marks the same and each run compared by the rule of the
        /// declaration its part names (<see cref="Parted"/>): as written, or by its language's fold (<see cref="NameCase.Same"/>),
        /// which may leave characters out, so a run is compared whole, never a character with the one standing where it stands;
        /// a setter's name names setters alone, the name without its <c>=</c> a setter and every other declaration of it.
        /// </summary>
        internal List<GraphCard> Alike(string name)
        {
            var plain = PlainOf(name);
            var marks = plain.Written.Count(Parting.Contains);
            var marked = plain.Written.Length > 0 && Parting.Contains(plain.Written[0]);

            bool Is((int At, string Written, bool Setter) card)
            {
                if (!(card.Setter || !plain.Setter))
                {
                    return false;
                }

                // Where the declaration's runs the name is compared with begin: at as many marks from its end as the name holds,
                // where the name begins with one; else after one more, which is a dot or none - the name begins a place.
                var from = card.Written.Length;

                for (var seen = 0; seen < marks + (marked ? 0 : 1); seen++)
                {
                    from = from > 0 ? card.Written.AsSpan(0, from).LastIndexOfAny(Parting) : -1;

                    if (from < 0 && (marked || seen < marks))
                    {
                        return false;
                    }
                }

                if (!marked && from >= 0 && card.Written[from] != '.')
                {
                    return false;
                }

                from = marked ? from : from + 1;

                var parts = _parts[card.At];
                var part = 0;
                var asked = 0;

                for (var held = from; held <= card.Written.Length;)
                {
                    var heldEnd = card.Written.AsSpan(held).IndexOfAny(Parting) is var mark and >= 0 ? held + mark : card.Written.Length;
                    var askedEnd = plain.Written.AsSpan(asked).IndexOfAny(Parting) is var its and >= 0 ? asked + its : plain.Written.Length;

                    while (part < parts.Length - 1 && parts[part].End <= held)
                    {
                        part++;
                    }

                    var heldRun = card.Written.AsSpan(held, heldEnd - held);
                    var askedRun = plain.Written.AsSpan(asked, askedEnd - asked);

                    if (!(parts[part].Folding is { } folding ? folding.Same(heldRun, askedRun) : heldRun.SequenceEqual(askedRun))
                        || (heldEnd < card.Written.Length && card.Written[heldEnd] != plain.Written[askedEnd]))
                    {
                        return false;
                    }

                    (held, asked) = (heldEnd + 1, askedEnd + 1);
                }

                return true;
            }

            return plain.Written.Length == 0 ? [] : InOrder(_byName[NameCase.Key(plain.Name)].Where(Is).Select(card => card.At));
        }

        private List<GraphCard> InOrder(IEnumerable<int> places) => [.. places.Distinct().Order().Select(at => Cards[at])];

        /// <summary>The marks that part a plain spelling's places, which no fold folds or leaves out: a dot, and a bracket that opens a quoted place.</summary>
        private static System.Buffers.SearchValues<char> Parting { get; } = System.Buffers.SearchValues.Create(".[");

        /// <summary><paramref name="name"/> spelt plainly, with its last place and whether it names a setter: no type arguments, no count of them, a setter's name without its <c>=</c> (<see cref="GraphSitesSearch.Setter"/>), and an operator's name with no white space in it, nor its conversion's <c>implicit</c> or <c>explicit</c>.</summary>
        private static (string Name, string Written, bool Setter) PlainOf(string name)
        {
            if (CodeOperator.In(name) is not { } operation)
            {
                // A setter is indexed as a source writes it, without its '=', so a written name names the setter beside its
                // getter; it says it is one, so a setter's own name names no getter.
                var dotted = WithoutTypeArguments(Dotted(name));
                var setter = GraphSitesSearch.Setter(dotted);
                var written = setter ?? dotted;

                return (CodeKeyPaths.Last(written), written, setter is not null);
            }

            var scope = name[..operation.Word].TrimEnd();

            foreach (var conversion in (string[])["implicit", "explicit"])
            {
                if (scope.EndsWith(conversion, StringComparison.Ordinal))
                {
                    scope = scope[..^conversion.Length];
                }
            }

            scope = WithoutTypeArguments(Dotted(scope).TrimEnd('.', ' '));

            return (operation.Key, scope.Length > 0 ? $"{scope}.{operation.Key}" : operation.Key, false);
        }
    }

    /// <summary>The declarations inside the type <paramref name="id"/> names - and every other part of its declaration - each with its span and hash; <paramref name="id"/> is a node the view holds.</summary>
    /// <param name="id">A type node's id, the view's.</param>
    public IReadOnlyList<GraphCard> OutlineType(string id)
        => [.. OneDeclaration(id).SelectMany(one => _held.Out(one))
            .Where(edge => string.Equals(edge.Kind, CodeEdgeKinds.Contains, StringComparison.Ordinal))
            .Select(edge => edge.To)
            .Where(Holds)
            .Distinct(StringComparer.Ordinal)
            .Select(Card)
            .OrderBy(card => card.Path, StringComparer.Ordinal)
            .ThenBy(card => card.Start)
            .ThenBy(card => card.Id, StringComparer.Ordinal)];

    /// <summary>
    /// The repository at a glance, as an <c>outline</c> asked of neither a file nor a symbol gives it: its projects, each
    /// top directory with how many files it holds, and each namespace with how many declarations it holds.
    /// </summary>
    public GraphOverview Overview()
    {
        var (projects, directories) = Tops();
        var namespaces = _held.OfKind(CodeNodeKinds.Namespace).Select(Card)
            .Select(card => (Card: card, Declarations: OutlineType(card.Id), Files: (IReadOnlyList<string>)[.. Parts(card.Id).Select(part => part.Path)]))
            .OrderBy(one => one.Card.Qualified, StringComparer.Ordinal).ThenBy(one => one.Card.Id, StringComparer.Ordinal)
            .ToList();

        return new GraphOverview(projects, directories, namespaces);
    }

    /// <summary>The projects and top directories of an <see cref="Overview"/>, for what tells no namespace: finding those goes through every declaration.</summary>
    internal (IReadOnlyList<GraphCard> Projects, IReadOnlyList<(string Directory, IReadOnlyList<string> Files)> Directories) Tops()
        => ([.. _held.OfKind(CodeNodeKinds.Project).Select(Card).OrderBy(card => card.Path, StringComparer.Ordinal).ThenBy(card => card.Id, StringComparer.Ordinal)],
            [.. _read.Files.Keys
                .GroupBy(TopDirectory, StringComparer.Ordinal)
                .Select(group => (Directory: group.Key, Files: (IReadOnlyList<string>)[.. group.Order(StringComparer.Ordinal)]))
                .OrderBy(directory => directory.Directory, StringComparer.Ordinal)]);

    /// <summary>
    /// The files the view holds under the directory <paramref name="directory"/> names - its subdirectories' among them - by
    /// path, or null where it holds none there (<see cref="DirectoryNamed"/>: the tree's root names every file). Where the
    /// tree's file system finds a name in any case (<paramref name="comparison"/> ignores case), a directory written in
    /// another case names the files it holds.
    /// </summary>
    /// <param name="directory">A directory an agent or a person wrote, relative to the tree.</param>
    /// <param name="comparison">How the tree's file system compares names, as it answers for itself.</param>
    public IReadOnlyList<string>? FilesUnder(string directory, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(directory);

        var named = DirectoryNamed(directory);
        var under = named.Length == 0 ? _read.Files.Keys : _read.Files.Keys.Where(path => path.StartsWith(named + "/", comparison));
        List<string> files = [.. under.Order(StringComparer.Ordinal)];

        return files.Count == 0 ? null : files;
    }

    /// <summary>
    /// The directory <paramref name="directory"/> names, as the view's paths spell it: its separators forward, a leading
    /// <c>./</c> and a trailing separator read as none, and the tree's root - <c>.</c> - empty.
    /// </summary>
    /// <param name="directory">A directory an agent or a person wrote, relative to the tree.</param>
    public static string DirectoryNamed(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);

        var named = CodeGraphIds.Slashed(directory);

        while (named.StartsWith("./", StringComparison.Ordinal))
        {
            named = named[2..];
        }

        named = named.TrimEnd('/');
        return named == "." ? string.Empty : named;
    }

    /// <summary>
    /// Whether the file the view holds at <paramref name="path"/> is test code: it declares a test - one its implementation
    /// marks, or one the link finds a test by the type it is built on (<see cref="CodeGraphLinker.TestsByType"/>) - so its
    /// classes, fixtures and helpers beside the tests are test code too.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as an agent or the tool spells it.</param>
    public bool TestFile(string path) => HeldPath(path) is { } held && _held.IsTestFile(held);

    /// <summary>
    /// The declarations at the top of the file at <paramref name="path"/> - each type and member no type or member of the file
    /// is declared around, a namespace's among them - by line, each with what it and every declaration inside it exercise as
    /// tests (<see cref="GraphRelations.Tested"/>), each once, by qualified name. Each declaration of the file is read once -
    /// the outermost type or member it is, or is inside, found from its parent's - so a file's top costs its own declarations
    /// and their edges. None where the view holds no such file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IReadOnlyList<GraphTopDeclaration> TopDeclarations(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (OutlineFile(path) is not { } declared)
        {
            return [];
        }

        // The outermost type or member each declaration is, or is declared inside; null for one inside none.
        var outermost = new Dictionary<string, string?>(StringComparer.Ordinal);

        string? OutermostOf(string id)
        {
            // Up from the declaration to the first one already read, the file's top or one passed already; then down again
            // from the outermost, each one read once.
            var chain = new List<string>();
            var passed = new HashSet<string>(StringComparer.Ordinal);
            var at = (string?)id;

            while (at is not null && !outermost.ContainsKey(at) && passed.Add(at))
            {
                chain.Add(at);
                at = ParentIn(at, path);
            }

            var above = at is not null ? outermost.GetValueOrDefault(at) : null;

            for (var index = chain.Count - 1; index >= 0; index--)
            {
                above ??= DeclaredIn(chain[index], path)?.Node.Kind is CodeNodeKinds.Type or CodeNodeKinds.Member ? chain[index] : null;
                outermost[chain[index]] = above;
            }

            return outermost[id];
        }

        var tested = new Dictionary<string, Dictionary<string, GraphCard>>(StringComparer.Ordinal);

        foreach (var card in declared)
        {
            if (OutermostOf(card.Id) is not { } top)
            {
                continue;
            }

            foreach (var step in Steps(card.Id, GraphRelations.Edges(GraphRelations.Tested)))
            {
                (tested.TryGetValue(top, out var targets) ? targets : tested[top] = new(StringComparer.Ordinal)).TryAdd(step.To, Card(step.To));
            }
        }

        return [.. declared
            .Where(card => OutermostOf(card.Id) == card.Id)
            .Select(card => new GraphTopDeclaration(
                card,
                tested.TryGetValue(card.Id, out var targets) ? [.. targets.Values.OrderBy(target => target.Qualified, StringComparer.Ordinal).ThenBy(target => target.Id, StringComparer.Ordinal)] : []))];
    }

    /// <summary>
    /// What the node <paramref name="id"/> names is declared inside in the file at <paramref name="path"/>, outermost first:
    /// the file's own node, then each declaration around it there - a namespace's part in that file, a type, a member - as
    /// the file's extract nests them (<see cref="ExtractNode.Parent"/>), each by its part in that file. None for the file's
    /// own node. The walk up knows what it passed, so a parent named twice ends it.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="path">A file that declares it, relative to the tree with forward separators.</param>
    public IReadOnlyList<GraphCard> Containers(string id, string path)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(path);

        var file = CodeGraphIds.FileId(path);

        if (id == file)
        {
            return [];
        }

        var chain = new List<GraphCard>();
        var passed = new HashSet<string>(StringComparer.Ordinal) { id, file };

        for (var at = ParentIn(id, path); at is not null && passed.Add(at) && Part(at, path) is { } part; at = ParentIn(at, path))
        {
            chain.Add(part);
        }

        if (Part(file, path) is { } whole)
        {
            chain.Add(whole);
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// The declarations directly inside the node <paramref name="id"/> names: of a file's own node, those at the top of the
    /// file at <paramref name="path"/> - declared inside no other of it - by line; of any other node, those it contains, with
    /// every other part of its declaration (<see cref="OutlineType"/>).
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="path">A file that declares it, relative to the tree with forward separators.</param>
    public IReadOnlyList<GraphCard> Inside(string id, string path)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(path);

        return id == CodeGraphIds.FileId(path)
            ? [.. (OutlineFile(path) ?? []).Where(card => ParentIn(card.Id, path) is null)]
            : OutlineType(id);
    }

    /// <summary>
    /// The declarations beside the node <paramref name="id"/> names in the nearest of what it is declared inside in the file
    /// at <paramref name="path"/> (<see cref="Containers"/>): every other declaration directly inside that one
    /// (<see cref="Inside"/>), the parts of the node's own declaration left out. None for a file's own node.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="path">A file that declares it, relative to the tree with forward separators.</param>
    public IReadOnlyList<GraphCard> Siblings(string id, string path)
    {
        if (Containers(id, path) is not [.., var nearest])
        {
            return [];
        }

        var own = OneDeclaration(id).ToHashSet(StringComparer.Ordinal);
        return [.. Inside(nearest.Id, path).Where(card => !own.Contains(card.Id))];
    }

    /// <summary>
    /// The declarations just before and just after the node <paramref name="id"/> names in the file at <paramref name="path"/>:
    /// of those that end before it begins, the one that ends last - of those ending there, the outermost - and of those that
    /// begin after it ends, the one that begins first - of those beginning there, the outermost; none on a side no declaration
    /// stands on. What it is declared inside and what it holds stand on neither, for their lines meet its own.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="path">A file that declares it, relative to the tree with forward separators.</param>
    public (GraphCard? Before, GraphCard? After) Beside(string id, string path)
    {
        if (Part(id, path) is not { } card || OutlineFile(path) is not { } declared)
        {
            return (null, null);
        }

        return (
            declared.Where(other => other.End < card.Start).OrderByDescending(other => other.End).ThenBy(other => other.Start).ThenBy(other => other.Id, StringComparer.Ordinal).FirstOrDefault(),
            declared.Where(other => other.Start > card.End).OrderBy(other => other.Start).ThenByDescending(other => other.End).ThenBy(other => other.Id, StringComparer.Ordinal).FirstOrDefault());
    }

    /// <summary>The name of <paramref name="card"/>'s node, after that of the type it is declared in where it is in one.</summary>
    /// <param name="card">A node's card.</param>
    public string NameInType(GraphCard card)
        => TypeAndName(card) is var (type, name) && type is not null ? $"{type}.{name}" : name;

    /// <summary>The name of <paramref name="card"/>'s node, and that of the type it is declared in; null where it is in none.</summary>
    /// <param name="card">A node's card.</param>
    internal (string? Type, string Name) TypeAndName(GraphCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return (ParentIn(card.Id, card.Path) is { } parent && _held.Speaking(parent) is { } at && at.Node.Kind == CodeNodeKinds.Type ? at.Node.Name : null, card.Name);
    }

    /// <summary>The node <paramref name="id"/>'s declaration in the file at <paramref name="path"/> is declared inside, by id; null at the file's top, or where the file declares none of it.</summary>
    private string? ParentIn(string id, string path) => DeclaredIn(id, path)?.Node.Parent?.Whole();

    /// <summary>The file's lines <paramref name="card"/> spans, read fresh from <paramref name="lines"/>; the caller has checked the hash.</summary>
    /// <param name="card">The node whose span to read.</param>
    /// <param name="lines">The file's lines as they stand now.</param>
    public static IReadOnlyList<string> Body(GraphCard card, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(lines);

        var start = Math.Clamp(card.Start, 1, Math.Max(1, lines.Count));
        var end = Math.Clamp(card.End, start, lines.Count);
        return [.. Enumerable.Range(start - 1, Math.Max(0, end - start + 1)).Select(at => lines[at])];
    }

    /// <summary>The node <paramref name="id"/> names across its files - and every other part of its declaration across its - so <c>body</c> and <c>edit</c> read each span and recompute its hash.</summary>
    /// <param name="id">A node's id, the view's.</param>
    public IReadOnlyList<NodeAt> At(string id)
        => OneDeclaration(id).SelectMany(PartsOf).ToList();

    /// <summary>The places the node <paramref name="id"/> names is declared at itself, without the other parts of its declaration; none of a file's own node, and of one the view does not hold.</summary>
    /// <param name="id">A node's id.</param>
    internal IReadOnlyList<NodeAt> PartsOf(string id) => _held.Declared(id);

    /// <summary>
    /// Each file's definition of the name of the node <paramref name="id"/> names, by the file, where several files each
    /// define it and each definition is its program's own (<see cref="ICodeGraphExtractor.DefinesForItsProgram"/>): a
    /// function two programs of the tree each define; none of any other node.
    /// </summary>
    /// <param name="id">A node's id.</param>
    internal IReadOnlyList<NodeAt> DefinitionsOf(string id)
        => Affecting.Definitions.SeveralOf(id) is { } several
            ? [.. several.Of.Values.SelectMany(held => held).Select(one => DeclaredIn(one.Id, one.Path)).OfType<NodeAt>().OrderBy(at => at.Path, StringComparer.Ordinal).ThenBy(at => at.Node.Start)]
            : [];

    /// <summary>
    /// Whether the graph may miss an edge of a node, so an answer that gives none of it adds a text search: its file carries a
    /// <c>generated</c> or a <c>dynamic</c> mark - code its language's resolver could not bind among them -, or it names what a
    /// file read by no resolver could not find; or it is a macro some use of which is not told (<see cref="UntoldUses"/>). What a resolver bound outside the repository (<see cref="FileExtract.Bound"/>) is sure.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    public bool Unsure(string id)
        => _held.Declared(id) is { Count: > 0 } at
            ? Generated(at[0].Path) || Dynamic(at[0].Path) || UntoldUses(id).Count > 0 || (_held.External(id) > 0 && _held.Said(at[0].Path) is not { Bound: true })
            : _held.External(id) > 0;

    /// <summary>Whether the file at <paramref name="path"/> is generated code: its entry says so, or holds the mark a later sync keeps it generated by.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool Generated(string path)
        => _read.Files.TryGetValue(path, out var entry)
            && (string.Equals(entry.State, CodeFileStates.Generated, StringComparison.Ordinal)
                || (CodeFileStates.Extracted.Contains(entry.State, StringComparer.Ordinal) && entry.Why is not null));

    /// <summary>Whether the file at <paramref name="path"/> holds a place its implementation could not bind: a text search where its nodes are named.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public bool Dynamic(string path) => _held.Said(path) is { Dynamic: true };

    /// <summary>
    /// Whether a node of <paramref name="kind"/> on the lines <paramref name="start"/> to <paramref name="end"/> of the file at <paramref name="path"/> holds a place its implementation could not bind, and
    /// where the first is and how many more it holds, each with why in what is said of the node asked about (<see cref="UnreadOf"/>): one in its lines, one before their end whose reading goes on past it (<see cref="ExtractDynamic.ReachesOn"/>), or one that is the whole file's, which names
    /// no place. Of a file's own node, and of a declaration only generated code makes, which stands on no line of it, any the file holds. So a function beside the one that holds the place says nothing of it.
    /// Work of two looks by line, however many places the file holds.
    /// </summary>
    internal (bool Holds, string? At) UnboundIn(string kind, string path, int start, int end)
    {
        if (!Dynamic(path))
        {
            return (false, null);
        }

        var marks = _unboundPlaces.GetOrAdd(path, of => UnboundPlaces.Of(MarksIn(of)));

        if (marks.Whole)
        {
            return (true, null);
        }

        // Its marks are those of code of the file, each on a line of it.
        if (kind is CodeNodeKinds.File or CodeNodeKinds.Generated)
        {
            (start, end) = (1, int.MaxValue);
        }

        var first = Walks.Bisect.First(marks.InOrder.Count, at => marks.InOrder[at].Line >= start);
        var past = Walks.Bisect.First(marks.InOrder.Count, at => marks.InOrder[at].Line > end);
        var before = marks.On is { } on && on.Line < start ? on : null;

        return before is null && first == past ? (false, null)
            : (true, Said(before ?? marks.InOrder[first], before is null ? past - first - 1 : past - first));

        static string Said(ExtractDynamic mark, int more)
            => string.Create(CultureInfo.InvariantCulture, $"{(mark.ReachesOn ? $"from line {mark.Line} on" : $"at line {mark.Line}")}{(more > 0 ? $" and {more} more" : string.Empty)}");
    }

    /// <summary>The places <see cref="UnboundIn"/> tells of, by path: each file's read once a view.</summary>
    private readonly ConcurrentDictionary<string, UnboundPlaces> _unboundPlaces = new(StringComparer.Ordinal);

    /// <summary>The places of a file its implementation could not bind.</summary>
    /// <param name="Whole">Whether one is the whole file's.</param>
    /// <param name="On">The first whose reading goes on past its line; null where none does.</param>
    /// <param name="InOrder">Each on a line, by it.</param>
    private sealed record UnboundPlaces(bool Whole, ExtractDynamic? On, IReadOnlyList<ExtractDynamic> InOrder)
    {
        public static UnboundPlaces Of(IReadOnlyList<ExtractDynamic> marks)
        {
            List<ExtractDynamic> inOrder = [.. Work.Each(marks).Where(mark => mark.IsUnbound && !CodeGraphResolverMarks.IsWholeFile(mark.Kind)).OrderBy(mark => mark.Line).ThenBy(mark => mark.Why, StringComparer.Ordinal)];
            return new(marks.Any(mark => CodeGraphResolverMarks.IsWholeFile(mark.Kind)), inOrder.FirstOrDefault(mark => mark.ReachesOn), inOrder);
        }
    }

    /// <summary>
    /// Each mark that some use of the node <paramref name="id"/>, a text that takes its name's place, may be told by nothing (<see cref="CodeGraphResolverMarks.UsesUntold"/>), with the file it stands
    /// in; none of any other node, for the mark is of the macro alone, whatever else holds its line.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    internal IReadOnlyList<(string Path, ExtractDynamic Mark)> UntoldUses(string id)
        => [.. PartsOf(id).Where(part => part.Node.Textual).SelectMany(part =>
        {
            var marked = _untoldUses.GetOrAdd(part.Path, path => [.. Work.Each(MarksIn(path)).Where(mark => mark.Kind == CodeGraphResolverMarks.UsesUntold).OrderBy(mark => mark.Line)]);
            var first = Walks.Bisect.First(marked.Count, at => marked[at].Line >= part.Node.Start);
            return Work.Each(marked.Skip(first).TakeWhile(mark => mark.Line <= part.Node.End)).Select(mark => (part.Path, mark));
        })];

    /// <summary>The marks <see cref="UntoldUses"/> tells of, by path, in the order of their lines: each file's read once a view, however many of its macros are asked of.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<ExtractDynamic>> _untoldUses = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the view holds the file at <paramref name="path"/> as one it parsed - the state the narrowing of a whole
    /// read is held to, for a file the graph parsed is one it can serve an outline and bodies of instead.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as an agent or the tool spells it.</param>
    public bool Parsed(string path)
        => HeldPath(path) is { } held && _read.Files.TryGetValue(held, out var entry)
            && string.Equals(entry.State, CodeFileStates.Parsed, StringComparison.Ordinal);

    /// <summary>
    /// Why the graph is not sure of the file at <paramref name="path"/> - a whole read of it is let past the narrowing
    /// as an escape <c>lowConfidence</c> - or null where it is sure: the file carries a <c>dynamic</c> mark, is marked
    /// <c>generated</c>, or more than a quarter of the references its nodes make are edges of <c>candidates</c>.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as an agent or the tool spells it.</param>
    public string? UnsureOfFile(string path)
    {
        if (HeldPath(path) is not { } held)
        {
            return null;
        }

        if (Dynamic(held))
        {
            return "the graph cannot bind part of it";
        }

        if (Generated(held))
        {
            return "the graph holds it as generated code";
        }

        return MostlyCandidates(held) is { } edges
            ? $"more than a quarter of its {edges.ToString(CultureInfo.InvariantCulture)} references the linker left candidates"
            : null;
    }

    /// <summary>
    /// How many references the nodes of the file at <paramref name="held"/> make that say how sure the graph is, where more
    /// than a quarter of them the linker left candidates; null where no more than a quarter are, or it makes none. The one
    /// rule of a file the graph is unsure of for its candidates (<see cref="UnsureOfFile"/>).
    /// </summary>
    private int? MostlyCandidates(string held) => LeftCandidates(held) is { } left && left.Unsure * 4 > left.Edges ? left.Edges : null;

    /// <summary>
    /// The signs the file at <paramref name="path"/> gives of what the implementation of its language does not see
    /// (<see cref="CodeGraphLimit.Signs"/>): the kind of each dynamic mark its reading made, and each sign the linker found its nodes'
    /// references and its imports give (<see cref="CodeGraphSymbolsFile.Signs"/>) - why one counted external named nothing, why one was
    /// left candidates, an import taken as several places - however few, each such is the limit it names; each once, in order. Read
    /// once a file a view, where first asked.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree, as an agent or the tool spells it.</param>
    public IReadOnlyList<string> SignsOf(string path)
    {
        if (HeldPath(path) is not { } held)
        {
            return [];
        }

        return _signs.GetOrAdd(held, file =>
            [
                .. (_held.Said(file)?.Marks ?? []).Select(mark => mark.Kind)
                    .Concat(InFile(file).SelectMany(id => _held.Signs(id)))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ]);
    }

    /// <summary>The signs each file gives, by the path the view holds it at, as <see cref="SignsOf"/> first read them.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _signs = new(StringComparer.Ordinal);

    /// <summary>The kind a file's name gives it: its extension with its dot, or its name where it has none (Makefile, Dockerfile).</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public static string FileKind(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = CodeGraphIds.FileName(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[dot..] : name;
    }

    /// <summary>
    /// The tier the file at <paramref name="path"/> is of, as the repository's map names its parts: the project nearest
    /// above it - each project file of the nearest directory that holds one, by its path - or, where no project is above it,
    /// the top directory the outline names it in (<see cref="Overview"/>). Read by walking the file's directories up, each
    /// once.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public string TierOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var projects = _projects.Value;

        for (var directory = CodeGraphIds.DirectoryOf(path); ; directory = CodeGraphIds.DirectoryOf(directory))
        {
            if (projects.TryGetValue(directory, out var files))
            {
                return $"project {string.Join(", ", files.Select(ReportText.Printable))}";
            }

            if (directory.Length == 0)
            {
                return $"directory {ReportText.Printable(TopDirectory(path))}";
            }
        }
    }

    /// <summary><see cref="TierOf"/>, by the name alone: the project files', or the top directory's.</summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public string TierNameOf(string path)
    {
        var tier = TierOf(path);
        return tier[(tier.IndexOf(' ', StringComparison.Ordinal) + 1)..];
    }

    /// <summary>The project files the view holds, by the directory each stands in - the tree's root as empty - each directory's in order.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> _projects;

    /// <summary>The top directory a file is in, as the outline lists the repository's: its first directory with a slash, or <c>.</c> for a file at the tree's root.</summary>
    internal static string TopDirectory(string path) => path.IndexOf('/') is var slash and > 0 ? path[..slash] + "/" : ".";

    /// <summary>
    /// How many references the nodes of the file at <paramref name="held"/> make that say how sure the graph is of what they
    /// name, and how many of them the linker left candidates - each counted as an edge to each declaration it may be, as the
    /// linker found it: one left a set of candidates (<see cref="CodeCandidateSet"/>) counts as many as the set holds, in both,
    /// and one bound to a declaration counts one. A use is recall and never a doubt, and no edge of the file's structure is
    /// one. None where the file makes none.
    /// </summary>
    private (int Edges, int Unsure)? LeftCandidates(string held)
    {
        var edges = 0;
        var unsure = 0;

        foreach (var id in InFile(held))
        {
            foreach (var edge in _held.Out(id))
            {
                if (string.Equals(edge.Kind, CodeEdgeKinds.Contains, StringComparison.Ordinal)
                    || string.Equals(edge.Kind, CodeEdgeKinds.Declares, StringComparison.Ordinal)
                    || CodeEdgeKinds.Recall(edge.Kind))
                {
                    continue;
                }

                // An edge to a set of candidates weighs as many as the set holds, as an edge to each of them would.
                var weight = IsCandidates(edge.To) ? _held.Out(edge.To).Count() : 1;
                edges += weight;

                if (CodeConfidences.Unsure(edge.Confidence))
                {
                    unsure += weight;
                }
            }
        }

        return edges > 0 ? (edges, unsure) : null;
    }

    /// <summary>
    /// What an answer about the file at <paramref name="path"/> says the graph does not hold of it, a line each: the state
    /// it is held in where no implementation read it, with why; where its implementation stopped reading it or could not
    /// bind it, how many places, then each of them by line and why, in the file's order - every one, however many - each one
    /// line, the file's path and each why printable (<see cref="ReportText.Printable"/>). None where the graph holds the
    /// whole of it, or where the view holds no such file.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    public IReadOnlyList<string> Unread(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!_read.Files.TryGetValue(path, out var entry))
        {
            return [];
        }

        if (!CodeFileStates.Extracted.Contains(entry.State, StringComparer.Ordinal))
        {
            return [entry.Why is { } why ? $"{ReportText.Printable(path)} is {entry.State}: {ReportText.Printable(why)}" : $"{ReportText.Printable(path)} is {entry.State}"];
        }

        var lines = new List<string>();

        if (string.Equals(entry.State, CodeFileStates.Listed, StringComparison.Ordinal))
        {
            lines.Add($"{ReportText.Printable(path)} is {entry.State}: no implementation of the graph reads its language");
        }

        if (_held.Said(path)?.Marks.Where(mark => mark.IsUnbound).ToList() is { Count: > 0 } dynamic)
        {
            if (dynamic.Count > 1)
            {
                lines.Add($"{ReportText.Counted(dynamic.Count, "place")} the graph cannot bind:");
            }

            lines.AddRange(dynamic
                .OrderBy(mark => mark.Line)
                .ThenBy(mark => mark.Why, StringComparer.Ordinal)
                .Select(mark => $"line {mark.Line.ToString(CultureInfo.InvariantCulture)}: {ReportText.Printable(mark.Why)}"));
        }

        return lines;
    }

    /// <summary>
    /// What an answer about the node <paramref name="card"/> says the graph does not hold of it: of a file or a
    /// configuration key, what <see cref="Unread"/> says of its file; of any other node, what its language's resolver could
    /// not bind of it (<see cref="CodeGraphResolverMarks"/>), and what its reader could not - a call on a value of no type told, a member by a computed name - that no build binds its file, or that a build of it does not,
    /// with why, then each place in
    /// its lines the compiler found in error or bound to a declaration the graph holds no node of, by line and with its
    /// resolver's words - its resolver's marks and the view's of a reference the link finds no node of the target of
    /// (<see cref="IGraphLookups.Unplaced"/>) alike - so an answer that names nothing of it
    /// says why, and never answers by a name instead. Of a declaration only generated code declares, each such place of its own
    /// code, which its project says (<see cref="ExtractBuilt.Dynamic"/>). Of a macro, that some use of it is not told (<see cref="UntoldUses"/>). None where its resolver bound the whole of it.
    /// </summary>
    /// <param name="card">A node the view holds.</param>
    public IReadOnlyList<string> UnreadOf(GraphCard card)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (string.Equals(card.SubKind, CodeSubKinds.Key, StringComparison.Ordinal) || string.Equals(card.Kind, CodeNodeKinds.File, StringComparison.Ordinal))
        {
            return Unread(card.Path);
        }

        // One only generated code declares stands in no file: each mark of its code says its id, and the file it is of.
        if (string.Equals(card.Kind, CodeNodeKinds.Generated, StringComparison.Ordinal))
        {
            return [.. _held.MarksOf(card.Id).Select(mark => ReportText.Printable(mark.Why)).Order(StringComparer.Ordinal)];
        }

        List<ExtractDynamic> marks = [.. _held.Said(card.Path)?.Marks ?? [], .. _held.Unplaced(card.Path)];

        return [
            .. marks.Where(mark => CodeGraphResolverMarks.IsWholeFile(mark.Kind))
                .Select(mark => $"{ReportText.Printable(card.Path)} {CodeGraphResolverMarks.Said(mark.Kind)}: {ReportText.Printable(mark.Why)}"),
            .. marks.Where(mark => mark.IsUnbound && !CodeGraphResolverMarks.IsWholeFile(mark.Kind) && (card.Start <= mark.Line || mark.ReachesOn) && mark.Line <= card.End)
                .Concat(UntoldUses(card.Id).Where(use => use.Path == card.Path).Select(use => use.Mark))
                .OrderBy(mark => mark.Line)
                .ThenBy(mark => mark.Why, StringComparer.Ordinal)
                .Select(mark => $"line {mark.Line.ToString(CultureInfo.InvariantCulture)}: {ReportText.Printable(mark.Why)}"),
        ];
    }

    /// <summary>
    /// The node of the file at <paramref name="path"/> at <paramref name="line"/>, as a text hit is turned to a card where one
    /// covers its line and a <c>path:line</c> names one - the file's own node, which holds every node the file declares, only
    /// where no other holds the line. At a line nodes begin on, the outermost of them: of those that end last, the one no
    /// other of them is declared inside, whatever their count - a one-line type, not its one member; a positional record, not
    /// its one parameter or several; a one-line enum, not a member; a one-line object, not its one key or several; a method
    /// that begins on a field's line, not the field - where several are, the one of them that makes a reference at the line,
    /// else the nearest node they are all declared inside. At any other line, the innermost node that holds it: of the nodes
    /// whose lines hold it, those of the tightest lines - the ones that begin last, of those the ones that end first - and of
    /// them the innermost, one no other of them is declared inside: a landmark, not the body of a page with no body element
    /// around it; a Vue component that spans its file. Where several are innermost, the one of the tightest the line declares
    /// them all inside; else the one of them that makes a reference at the line, and else the nearest node they are all
    /// declared inside, the file's own where they share none. A namespace whose lines are just those of another node - a
    /// Python module's, beside what its top does; the one its place gives a Razor file, which no line of it writes - is at
    /// none of them. Never one of them by the order of their ids. Read from the file's line index, made once a file a
    /// view (<see cref="LineIndex"/>), and one card made for the answer: a search of a file's every line asks it in time
    /// linear in the file's nodes and its references.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="line">A line of that file, from 1.</param>
    public GraphCard? AtLine(string path, int line)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (IdAtLine(path, line) is { } id)
        {
            return Card(id, path);
        }

        // Where no node the file declares holds the line, its own node does, as far as its lines go.
        return Part(CodeGraphIds.FileId(path), path) is { } file && file.Start <= line && line <= file.End ? file : null;
    }

    /// <summary>Each file's line index, by the path asked, as <see cref="AtLine(string, int)"/> first made it.</summary>
    private readonly ConcurrentDictionary<string, LineIndex> _lines = new(StringComparer.Ordinal);

    /// <summary>
    /// The line index of the file at <paramref name="path"/>: each node its extract declares there, by the lines the card
    /// of it in that file spans (<see cref="Card(string, string?)"/>: its first declaration there, <see cref="DeclaredIn"/>)
    /// and the node it is declared inside - but a namespace of just another node's lines, which has none of its own -
    /// and the nodes each line's references are made from - a probe, which asks whether a
    /// declaration is there, making none. Each node's declaration is looked up once, so a file's index costs its own nodes,
    /// never the other files a node it shares is declared in.
    /// </summary>
    private LineIndex LineIndexOf(string path)
    {
        var nodes = InFile(path)
            .Select(id => (Id: id, Node: DeclaredIn(id, path)?.Node))
            .Where(one => one.Node is not null)
            .Select(one => (one.Id, Node: one.Node!))
            .ToList();
        var spans = nodes.Where(one => one.Node.Kind != CodeNodeKinds.Namespace).Select(one => (one.Node.Start, one.Node.End)).ToHashSet();
        var declared = nodes
            .Where(one => one.Node.Kind != CodeNodeKinds.Namespace || !spans.Contains((one.Node.Start, one.Node.End)))
            .Select(one => new LineIndex.Spanned(one.Id, one.Node.Start, one.Node.End, one.Node.Parent?.Whole()))
            .ToList();

        return new LineIndex(declared, () => _held.Making(path));
    }

    /// <summary>
    /// The node at each line of one file, as <see cref="AtLine(string, int)"/> answers it. At a line some of the file's nodes
    /// begin on, the outermost of them - of those that end last, the ones no other of them is declared inside, and where
    /// several are, as the tightest are weighed below - weighed once a line, where the nodes are read in the order they begin.
    /// At any other line, the innermost node that holds it, made once by one sweep of the file's nodes in the order they
    /// begin, with an explicit stack of the nodes open at a line: a node is pushed on the line it begins on and passed over
    /// once a line past its end is reached, so the top of the stack is a node of the tightest lines, and the nodes of exactly
    /// its lines lie beneath it - the tightest at every line from one change of the top to the next. Each such set is weighed
    /// once, where it is first on top; a line asked reads its set by a search of the changes. Linear in the nodes and the
    /// references, besides the sort; no walk visits a node twice.
    /// </summary>
    private sealed class LineIndex
    {
        private readonly List<(int From, Tightest? Tightest)> _changes = [];
        private readonly Dictionary<int, string?> _beginning = [];
        private readonly Dictionary<string, string?> _parents = new(StringComparer.Ordinal);
        private readonly Lazy<ILookup<int, string>> _references;

        /// <summary>One node the file declares: its id, the lines it spans, and the node it is declared inside, where one is.</summary>
        /// <param name="Id">The node's id.</param>
        /// <param name="Start">Its first line.</param>
        /// <param name="End">Its last line.</param>
        /// <param name="Parent">The node it is declared inside, by id; null for one declared at the file's top.</param>
        public sealed record Spanned(string Id, int Start, int End, string? Parent);

        /// <param name="nodes">The file's nodes, each once.</param>
        /// <param name="references">Gives each reference's line and the node it is made from: asked where a line is told by them alone.</param>
        public LineIndex(IReadOnlyList<Spanned> nodes, Func<IReadOnlyList<(string From, int Line)>> references)
        {
            foreach (var node in nodes)
            {
                _parents.TryAdd(node.Id, node.Parent);
            }

            _references = new(() => references().ToLookup(reference => reference.Line, reference => reference.From));

            // Every line the open nodes can change at: where one begins, and the line after one ends.
            var sorted = nodes.Where(node => node.Start <= node.End)
                .OrderBy(node => node.Start)
                .ThenByDescending(node => node.End)
                .ThenBy(node => node.Id, StringComparer.Ordinal)
                .ToList();

            // Each line nodes begin on, weighed once: the nodes that begin there lie together, those that end last first.
            for (var first = 0; first < sorted.Count;)
            {
                var widest = new List<string>();
                var after = first;

                for (; after < sorted.Count && sorted[after].Start == sorted[first].Start; after++)
                {
                    if (sorted[after].End == sorted[first].End)
                    {
                        widest.Add(sorted[after].Id);
                    }
                }

                _beginning[sorted[first].Start] = Outermost(widest, sorted[first].Start);
                first = after;
            }

            var lines = sorted.Select(node => node.Start).Concat(sorted.Select(node => node.End + 1)).Distinct().Order().ToList();
            var open = new List<int>();
            var weighed = new Dictionary<int, Tightest>();
            var next = 0;

            foreach (var line in lines)
            {
                while (next < sorted.Count && sorted[next].Start <= line)
                {
                    open.Add(next++);
                }

                // A node past its end leaves once it is on top: one beneath an open node that began later cannot be the tightest.
                while (open.Count > 0 && sorted[open[^1]].End < line)
                {
                    open.RemoveAt(open.Count - 1);
                }

                Tightest? tightest = null;

                if (open.Count > 0 && !weighed.TryGetValue(open[^1], out tightest))
                {
                    // The nodes of exactly the top's lines lie right beneath it: they began on its line, pushed before it, and leave with it.
                    var top = sorted[open[^1]];
                    var members = new List<string>();

                    for (var at = open.Count - 1; at >= 0 && sorted[open[at]].Start == top.Start && sorted[open[at]].End == top.End; at--)
                    {
                        members.Add(sorted[open[at]].Id);
                    }

                    weighed[open[^1]] = tightest = new Tightest(this, members);
                }

                if (_changes.Count == 0 || !ReferenceEquals(_changes[^1].Tightest, tightest))
                {
                    _changes.Add((line, tightest));
                }
            }
        }

        /// <summary>The node at <paramref name="line"/>, by id, as <see cref="AtLine(string, int)"/> says it; null where no node of the file holds the line.</summary>
        public string? At(int line)
        {
            // A line nodes begin on is the outermost of them: a one-line type of its one member, the record of its one
            // parameter, the object of its one key.
            if (_beginning.TryGetValue(line, out var begun) && begun is not null)
            {
                return begun;
            }

            // The last change at or before the line.
            var low = 0;
            var high = _changes.Count - 1;
            var found = -1;

            while (low <= high)
            {
                var middle = low + ((high - low) / 2);

                if (_changes[middle].From <= line)
                {
                    found = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            if (found < 0 || _changes[found].Tightest is not { } tightest)
            {
                return null;
            }

            if (tightest.Innermost.Count == 1)
            {
                return tightest.Innermost[0];
            }

            if (tightest.Declaring is { } declaring)
            {
                return declaring;
            }

            // Of several innermost no node of the tightest holds, the one that makes a reference at the line.
            var making = _references.Value[line].Where(tightest.Holds).Distinct(StringComparer.Ordinal).ToList();

            return making.Count == 1 ? making[0] : making.Count > 1 ? Around(making, _ => true) : tightest.Around;
        }

        /// <summary>
        /// The node at a line some nodes begin on, of <paramref name="widest"/>, those that begin there and end last: the
        /// one no other of them is declared inside; where several are, the one of them that makes a reference at the line,
        /// else the nearest node those that do - or, where none does, all of them - are declared inside; null where they share
        /// none, and the line is read as any other.
        /// </summary>
        private string? Outermost(IReadOnlyList<string> widest, int line)
        {
            var of = widest.ToHashSet(StringComparer.Ordinal);
            List<string> outermost = [.. widest.Where(id => _parents.GetValueOrDefault(id) is not { } parent || !of.Contains(parent)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

            if (outermost.Count == 1)
            {
                return outermost[0];
            }

            var outer = outermost.ToHashSet(StringComparer.Ordinal);
            var making = _references.Value[line].Where(outer.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

            return making.Count == 1 ? making[0] : Around(making.Count > 1 ? making : outermost, _ => true);
        }

        /// <summary>
        /// The nearest node every one of <paramref name="ids"/> is declared inside, walking their parents while
        /// <paramref name="within"/> takes each: the first one's parents in order, each other's until it meets one of those -
        /// each walk knowing what it passed, so a parent named twice ends it; null where they meet at none.
        /// </summary>
        private string? Around(IReadOnlyList<string> ids, Func<string, bool> within)
        {
            var chain = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();

            for (var at = _parents.GetValueOrDefault(ids[0]); at is not null && within(at) && chain.TryAdd(at, order.Count); at = _parents.GetValueOrDefault(at))
            {
                order.Add(at);
            }

            var met = 0;

            foreach (var id in ids.Skip(1))
            {
                var passed = new HashSet<string>(StringComparer.Ordinal);
                var at = _parents.GetValueOrDefault(id);

                while (at is not null && within(at) && !chain.ContainsKey(at) && passed.Add(at))
                {
                    at = _parents.GetValueOrDefault(at);
                }

                if (at is null || !chain.TryGetValue(at, out var index))
                {
                    return null;
                }

                met = Math.Max(met, index);
            }

            return order.Count == 0 ? null : order[met];
        }

        /// <summary>
        /// The nodes of one file's tightest lines at some line, weighed once: those no other of them is declared inside, the
        /// one of them every such is declared inside where there are several, and the nearest node they are all declared
        /// inside beyond them.
        /// </summary>
        private sealed class Tightest
        {
            private readonly HashSet<string> _members;
            private readonly HashSet<string> _innermost;
            private readonly Lazy<string?> _around;

            public Tightest(LineIndex index, IReadOnlyList<string> members)
            {
                _members = members.ToHashSet(StringComparer.Ordinal);

                // A node declared inside another of the same lines has its parent among them: every node between holds them too.
                var outer = members.Select(member => index._parents.GetValueOrDefault(member)).OfType<string>().Where(_members.Contains).ToHashSet(StringComparer.Ordinal);

                Innermost = [.. members.Where(member => !outer.Contains(member)).Order(StringComparer.Ordinal)];
                _innermost = Innermost.ToHashSet(StringComparer.Ordinal);
                Declaring = Innermost.Count > 1 ? index.Around(Innermost, _members.Contains) : null;
                _around = new(() => index.Around(Innermost, _ => true));
            }

            /// <summary>Those no other of them is declared inside, by id, in order.</summary>
            public IReadOnlyList<string> Innermost { get; }

            /// <summary>Where several are innermost, the one of the tightest they are all declared inside, nearest them; null else.</summary>
            public string? Declaring { get; }

            /// <summary>The nearest node every innermost one is declared inside, of any lines; null where they share none.</summary>
            public string? Around => _around.Value;

            /// <summary>Whether <paramref name="id"/> is one of those no other of them is declared inside.</summary>
            public bool Holds(string id) => _innermost.Contains(id);
        }
    }

    /// <summary>Whether <paramref name="symbol"/> is written as a file is - with a separator, or as a <c>path:line</c> - rather than as a name.</summary>
    /// <param name="symbol">What an agent or a person wrote.</param>
    public static bool NamesAFile(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        var backslash = symbol.LastIndexOf('\\');
        return symbol.Contains('/', StringComparison.Ordinal) || (backslash >= 0 && symbol.IndexOf('.', backslash) > backslash) || FileLine(symbol) is not null;
    }

    /// <summary>The node at the file's line <paramref name="symbol"/> is written as (<see cref="FileLine"/>); null where it is written as none, or its line is past any a file holds.</summary>
    private GraphCard? AtLine(string symbol)
        => FileLine(symbol) is { } at && int.TryParse(at.Line, NumberStyles.None, CultureInfo.InvariantCulture, out var line)
            ? AtLine(HeldPath(at.File) ?? at.File, line)
            : null;

    /// <summary>
    /// The path of the file <paramref name="symbol"/> names by itself in the view - its file node's handle or id - or null where
    /// it names no file so: what a class's site that is its whole file may be written as.
    /// </summary>
    /// <param name="symbol">What an agent or a person wrote.</param>
    public string? FileNamed(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        return Naming(symbol.Trim()).Exact is { } card && string.Equals(card.Kind, CodeNodeKinds.File, StringComparison.Ordinal) ? card.Path : null;
    }

    /// <summary>The kind within a kind of the node <paramref name="id"/>, where the view holds it.</summary>
    private string? SubKindOf(string id) => _held.Declared(id) is { Count: > 0 } at ? at[0].Node.SubKind : null;

    private static double Score(GraphNamed card, string query, Terms terms)
    {
        if (string.Equals(card.Qualified, query, StringComparison.OrdinalIgnoreCase))
        {
            return 1000;
        }

        if (string.Equals(card.Name, query, StringComparison.OrdinalIgnoreCase))
        {
            return 500;
        }

        if (card.Qualified.StartsWith(query, StringComparison.OrdinalIgnoreCase) || card.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return 250;
        }

        if (terms.Whole <= 0)
        {
            return 0;
        }

        // A node's summary and its path count far less than its name: a word there is a twentieth of one in the name.
        var matched = NameWeight(Split(card.Qualified), terms) + ((Hits(card.Summary, terms) + Hits(card.Path, terms)) * 0.05);

        return matched / terms.Whole * 100;
    }

    /// <summary>
    /// How much of <paramref name="terms"/>' weight the <paramref name="words"/> of a name hold: each of the query's words the
    /// name holds whole, as often as the query says it, weighed by how rare it is - summed in one order, so names that
    /// hold the same words weigh alike.
    /// </summary>
    private static double NameWeight(IEnumerable<string> words, Terms terms)
        => words.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Sum(word => terms.Weight.GetValueOrDefault(word));

    /// <summary>How many of the query's words, each as often as it says it, <paramref name="text"/> holds.</summary>
    private static double Hits(string? text, Terms terms)
        => text is null ? 0 : Split(text).Distinct(StringComparer.Ordinal).Sum(word => terms.Count.GetValueOrDefault(word));

    /// <summary>
    /// <paramref name="symbol"/> with its language's own separators - C++'s and PHP's <c>::</c>, PHP's <c>\</c> - written as
    /// the model's <c>.</c>, as every qualified name is held, a leading separator dropped where the name begins with one
    /// (<c>::Foo</c>, <c>\Foo\Bar</c>); a dot the name itself begins with - a rule's <c>.header</c> - is the name's own, and kept.
    /// The separators part nothing inside a quoted place, in either quote mark (<see cref="CodeKeyPaths.OutsideQuotedNames"/>):
    /// <c>Logging.LogLevel["a\b::c.d"]</c> is a path of two places, its second the name <c>a\b::c.d</c>.
    /// </summary>
    internal static string Dotted(string symbol)
    {
        var dotted = CodeKeyPaths.OutsideQuotedNames(symbol, run => run.Replace("::", ".", StringComparison.Ordinal).Replace('\\', '.'));
        return symbol.StartsWith("::", StringComparison.Ordinal) || symbol.StartsWith('\\') ? dotted.TrimStart('.') : dotted;
    }

    /// <summary>
    /// Whether a word of <paramref name="name"/> begins at the capital at <paramref name="at"/>: one after a small letter (FoldAsync), or the last of a
    /// run of them that a small letter follows (XMLParser, IShape).
    /// </summary>
    private static bool BeginsAtCapital(string name, int at)
        => at > 0 && char.IsLetter(name[at - 1]) && char.IsUpper(name[at])
            && (!char.IsUpper(name[at - 1]) || (at + 1 < name.Length && char.IsLower(name[at + 1])));

    /// <summary>The words of <paramref name="name"/>: its parts at case changes, underscores, digits and dots, folded to lower case.</summary>
    /// <param name="name">A name, a query or a summary.</param>
    internal static IEnumerable<string> Split(string name)
    {
        var word = new System.Text.StringBuilder();

        for (var at = 0; at < name.Length; at++)
        {
            var ch = name[at];

            if (char.IsLetter(ch))
            {
                if (BeginsAtCapital(name, at))
                {
                    yield return word.ToString().ToLowerInvariant();
                    word.Clear();
                }

                word.Append(ch);
            }
            else
            {
                if (word.Length > 0)
                {
                    yield return word.ToString().ToLowerInvariant();
                    word.Clear();
                }
            }
        }

        if (word.Length > 0)
        {
            yield return word.ToString().ToLowerInvariant();
        }
    }

    /// <summary>
    /// A name <see cref="Find"/> is asked, and how a node's name holds the whole of it: letters in any case, and its words in their order however the two
    /// part them - <c>checkout graph</c>, <c>checkout_graph</c> and <c>CheckoutGraph</c> are one name. One written with its places
    /// (<c>Cart.Total</c>, <c>src/Cart.cs</c>) is asked of the qualified name; one of a single place of the node's own, or every member of a
    /// type would hold the type's.
    /// </summary>
    private sealed class AskedName
    {
        private readonly string _written;

        private readonly string _dotted;

        private readonly bool _places;

        private readonly string _joined;

        public AskedName(string query)
        {
            _written = query.Trim();
            _dotted = _written.Contains('/', StringComparison.Ordinal) ? _written : Dotted(_written);
            _places = _dotted.IndexOfAny(['.', '/'], Math.Min(1, _dotted.Length)) > 0;
            _joined = Joined(_dotted).Text;
        }

        /// <summary>How <paramref name="card"/>'s name holds it: 4 it is the qualified name, 3 the name or the last places, 2 the name begins with it, 1 it stands inside, from where a word begins to where one ends; 0 not at all.</summary>
        public int HeldBy(GraphNamed card)
        {
            if (Same(card.Qualified, _written) || Same(card.Qualified, _dotted))
            {
                return 4;
            }

            if (Same(card.Name, _written) || (_places && EndsAtAPlace(card.Qualified)))
            {
                return 3;
            }

            return HeldIn(_places ? card.Qualified : card.Name);
        }

        /// <summary>Whether a node of the simple name <paramref name="name"/> may hold it by that alone (<see cref="HeldBy"/>).</summary>
        public bool Names(string name) => Same(name, _written) || (!_places && HeldIn(name) > 0);

        /// <summary>Whether a node of the qualified name <paramref name="qualified"/> may hold it by that alone (<see cref="HeldBy"/>).</summary>
        public bool Qualifies(string qualified)
            => Same(qualified, _written) || Same(qualified, _dotted) || (_places && (EndsAtAPlace(qualified) || HeldIn(qualified) > 0));

        private int HeldIn(string name) => name.StartsWith(_dotted, StringComparison.OrdinalIgnoreCase) ? 2 : Inside(name);

        private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

        private bool EndsAtAPlace(string qualified)
            => qualified.Length > _dotted.Length && qualified.EndsWith(_dotted, StringComparison.OrdinalIgnoreCase) && qualified[^(_dotted.Length + 1)] is '.' or '/';

        private int Inside(string name)
        {
            if (_joined.Length == 0)
            {
                return 0;
            }

            var (text, begins) = Joined(name);

            for (var at = text.IndexOf(_joined, StringComparison.Ordinal); at >= 0; at = text.IndexOf(_joined, at + 1, StringComparison.Ordinal))
            {
                var end = at + _joined.Length;

                if (begins[at] && (end == text.Length || begins[end]))
                {
                    return at > 0 ? 1 : end == text.Length ? 3 : 2;
                }
            }

            return 0;
        }

        /// <summary>The letters and digits of <paramref name="name"/>, folded to lower case, with whether a word, or a number, begins at each.</summary>
        private static (string Text, List<bool> Begins) Joined(string name)
        {
            var text = new System.Text.StringBuilder(name.Length);
            var begins = new List<bool>(name.Length);

            for (var at = 0; at < name.Length; at++)
            {
                if (char.IsLetterOrDigit(name[at]))
                {
                    begins.Add(at == 0 || !char.IsLetterOrDigit(name[at - 1]) || char.IsLetter(name[at]) != char.IsLetter(name[at - 1]) || BeginsAtCapital(name, at));
                    text.Append(char.ToLowerInvariant(name[at]));
                }
            }

            return (text.ToString(), begins);
        }
    }

    /// <summary>
    /// A query's words: how often it says each, each weighed by how rare it is among the view's names (one where no name
    /// holds it) as often as it is said, and the whole of those weights - so a long query, a step's prompt, is scored against
    /// each node in the time its name's words take.
    /// </summary>
    private sealed class Terms
    {
        public Terms(IEnumerable<string> words, Func<string, double> weightOf)
        {
            var count = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var word in words)
            {
                count[word] = count.GetValueOrDefault(word) + 1;
            }

            Count = count;
            Weight = count.ToDictionary(word => word.Key, word => word.Value * weightOf(word.Key), StringComparer.Ordinal);
            Whole = Weight.Values.Sum();
        }

        public IReadOnlyDictionary<string, int> Count { get; }

        public IReadOnlyDictionary<string, double> Weight { get; }

        public double Whole { get; }
    }

    /// <summary>One place a node is declared: the file, and its extract there.</summary>
    /// <param name="Path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="Node">The node as that file's extract holds it.</param>
    public sealed record NodeAt(string Path, ExtractNode Node);
}

/// <summary>
/// What a <c>sites</c> answer looks for its data by, in the literals and in the text it searches alike, and the one owner of
/// whether a value or a line holds it (<see cref="Holds"/>): the word code and data write it by
/// (<see cref="CodebaseGraphQueries.SitesSearch"/>, or a quoted literal's value) as a whole word
/// (<see cref="GraphWord.Whole"/>); where the word is a class's or an id's selector as a rule writes it
/// (<c>.btn</c>, <c>#main</c>), the selector with no name character of a class after it - a hyphen among them, so
/// <c>.btn</c> is not held by <c>.btn-primary</c> - and its bare name as a whole word of a class list - beside the start or
/// the end, white space or a quote mark - as markup's class and id attributes and code's class names (<c>addClass('btn')</c>)
/// write it; where it is a name no source writes as the graph spells it, that name as a source writes it (<see cref="Named"/>);
/// and, of any word but a selector, each key path it names as an environment variable writes one, whole by the same rule.
/// No pattern is compiled of any of them, so none is refused for its length and none grows with how many key paths the data
/// names: the forms and every key path are looked for by their characters, each held whole by the one rule of it
/// (<see cref="HeldAmong"/>), in one pass of the text for all held alike at once (<see cref="EdgedRuns"/>), so no key path is left out. Each is compared as written, or - asked of a text a language that compares
/// names by a fold writes (<see cref="ComparedAs"/>) - by that fold, every form and key path alike.
/// </summary>
public sealed partial class GraphSitesSearch
{
    /// <summary>What every key path an environment variable writes holds: the double underscore it parts its places by (<see cref="CodeKeyPaths.Environment"/>).</summary>
    internal const string Separator = "__";

    /// <summary>The forms the word is held in: the word whole; of a selector, the selector as a rule writes it and its name as a class list does; or a name as a source writes it.</summary>
    private readonly IReadOnlyList<HeldForm> _words;

    private readonly HashSet<string> _spellings;

    /// <summary>What the search seeks, asked of a text alone: made where the first text is asked, for however many are.</summary>
    private readonly Lazy<Sought> _alone;

    /// <summary>The fold the forms and the key paths are folded by, and a text searched for them seen by (<see cref="ComparedAs"/>); null where they are as written.</summary>
    private readonly NameCase? _folding;

    /// <summary>
    /// Of a name a language gives a constructor its source calls by its type's name alone, asked where no node says whose it is:
    /// the name, and the forms it is held in as that language's and as a member of that name in any other - which the file
    /// searched decides between (<see cref="OfFile(string, CodeText)"/>); null where the forms are decided.
    /// </summary>
    private readonly UnnamedForms? _unnamed;

    /// <summary>Whether it seeks a literal's value, which every file holds as it is written, whatever its language (<see cref="Literal"/>).</summary>
    private readonly bool _literal;

    /// <summary>
    /// Each search <see cref="OfFile(string, CodeText)"/> has made of this one, by the decision it read a file by - the unnamed constructor's
    /// forms, as that language's or a member's, where there are any, and the fold its language compares names by - each made
    /// once, however many files are read so: a handful at most, never one a file.
    /// </summary>
    private readonly ConcurrentDictionary<(bool? Typed, NameCase Names), GraphSitesSearch> _ofFiles = new();

    private GraphSitesSearch(string word, string? selector, IReadOnlyList<HeldForm> words, HashSet<string> spellings, NameCase? folding = null, UnnamedForms? unnamed = null, bool literal = false)
    {
        Word = word;
        Selector = selector;
        _words = words;
        _spellings = spellings;
        _folding = folding;
        _unnamed = unnamed;
        _literal = literal;
        _alone = new(() => new Sought([this]));
    }

    /// <summary>What a selector's name is made of as a rule writes it: a word's characters and the hyphen.</summary>
    private static readonly HeldAmong OfASelector = new(static character => CodebaseGraphQueries.WordCharacter(character) || character == '-');

    /// <summary>What a class list's name is made of: every character but those that part one from the next (<see cref="ClassListEdge"/>).</summary>
    private static readonly HeldAmong OfAClassList = new(static character => !ClassListEdge(character));

    /// <summary>
    /// One form the word is held in, known by <paramref name="Said"/>: the characters <paramref name="Text"/>, held whole as
    /// <paramref name="Among"/> says. What a text holds of it is the text's own span of it, as the text writes it - in the text's
    /// case where the form is folded - never <paramref name="Said"/>, which tells the forms apart alone (<see cref="Named"/>).
    /// </summary>
    /// <param name="Said">What the form is known by, which no two of a search's forms share.</param>
    /// <param name="Text">The characters looked for, folded where the search is.</param>
    /// <param name="Among">How they are held whole.</param>
    private sealed record HeldForm(string Said, string Text, HeldAmong Among)
    {
        /// <summary>The word <paramref name="word"/>, held whole.</summary>
        public static HeldForm Whole(string word) => new(word, word, HeldAmong.Word);

        /// <summary>The name <paramref name="name"/>, written with white space or none between its signs and words (<see cref="HeldAmong.Written"/>).</summary>
        /// <param name="name">The name.</param>
        /// <param name="operation">Whether it is an operator's (<see cref="CodeOperator.In"/>).</param>
        public static HeldForm Written(string name, bool operation = false) => new(name, name, HeldAmong.Written(operation));

        /// <summary>The form folded by <paramref name="names"/>' fold (<see cref="NameCase.Fold(string)"/>), for a text seen by it; known by what it was.</summary>
        public HeldForm Folded(NameCase names) => this with { Text = names.Fold(Text) };
    }

    /// <summary>
    /// What a literal's <paramref name="value"/> is looked for by: as it is written, in every file whatever its language
    /// (<see cref="OfFile(string, CodeText)"/> leaves it as it is) - a quoted <c>sites</c> data's, and a deleted site's literal.
    /// </summary>
    /// <param name="value">The literal's value.</param>
    public static GraphSitesSearch Literal(string value)
    {
        var search = Of(value);
        return new GraphSitesSearch(search.Word, search.Selector, search._words, search._spellings, literal: true);
    }

    /// <summary>
    /// What a sites answer looks for <paramref name="word"/> by, and, where it is no selector, each of <paramref name="spellings"/>
    /// - the key paths it names as an environment variable writes them - but the word itself, each once.
    /// </summary>
    /// <param name="word">The data's word: the name code and data write it by, or a quoted literal's value.</param>
    /// <param name="spellings">The key paths it names, each as an environment variable writes it; none where it is left out.</param>
    /// <exception cref="ArgumentException">A spelling holds no double underscore, so it is no key path an environment variable writes.</exception>
    public static GraphSitesSearch Of(string word, IEnumerable<string>? spellings = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);

        var selector = CodebaseGraphQueries.SelectorName(word);

        return Made(
            word,
            selector,
            selector is null ? [HeldForm.Whole(word)]
                :
                [
                    new HeldForm(word, word, OfASelector),
                    new HeldForm(selector, selector, OfAClassList),
                ],
            spellings);
    }

    /// <summary>
    /// What the name <paramref name="name"/> is looked for by (<see cref="Of"/>), as a source writes where it declares or uses
    /// it: an operator's name with white space or none between its signs and words, each word whole and parted from the next where
    /// the name parts them (<see cref="CodeOperator"/>, <see cref="HeldAmong.Written"/>), an indexer's
    /// <c>this[]</c> by <c>this[</c>, its parameters after it, a finalizer's or a destructor's by its name after its tilde, a
    /// setter's - Dart's and JavaScript's <c>current=</c> - without its <c>=</c>; a constructor its language calls by its
    /// type's name alone (<see cref="ICodeGraphExtractor.UnnamedConstructor"/>, Dart's <c>new</c>) by its type
    /// (<paramref name="holder"/>) with its parameters after it, <c>Cart(</c>, and by its type's name and its own,
    /// <c>Cart.new</c> - never its own alone, the word <c>new</c> any text holds; and a member of that name in any other
    /// language as any member is, its own name whole, beside its type's name and its own, <c>Cart.new</c> and <c>Cart::new</c>;
    /// every other name whole.
    /// </summary>
    /// <param name="name">A name, as the graph or an agent spells it.</param>
    /// <param name="holder">The type the name is written after, where the name is one a language gives a constructor it calls by its type's name; null where it is none.</param>
    /// <param name="typed">
    /// Whether the name is that language's unnamed constructor of <paramref name="holder"/>: true or false where the node it names
    /// says, null where none does - both forms held, the file searched deciding between them (<see cref="OfFile(string, CodeText)"/>).
    /// </param>
    /// <param name="written">
    /// One more form the name is written in, whole - the data's last name as it is written beside the last key of the path it
    /// would spell, where that holds a double underscore - which is no key path and never among <see cref="Spellings"/>; null
    /// where there is none.
    /// </param>
    /// <param name="spellings">The key paths it names, each as an environment variable writes it.</param>
    internal static GraphSitesSearch Named(string name, string? holder, bool? typed, string? written, IEnumerable<string> spellings)
    {
        var search = NamedAlone(name, holder, typed, spellings);

        if (written is null || written == search.Word || search._words.Any(form => form.Said == written))
        {
            return search;
        }

        var form = HeldForm.Whole(written);

        return new GraphSitesSearch(search.Word, search.Selector, [.. search._words, form], search._spellings, unnamed: search._unnamed?.Adding(form));
    }

    /// <summary>What <paramref name="name"/> is looked for by, its holder <paramref name="holder"/> (<see cref="Named"/>), with no further form.</summary>
    private static GraphSitesSearch NamedAlone(string name, string? holder, bool? typed, IEnumerable<string> spellings)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        const string Indexer = "this[";

        if (CodeOperator.In(name) is { } operation)
        {
            return Made(name, selector: null, [HeldForm.Written(name[operation.Word..operation.End], operation: true)], spellings);
        }

        var spaced = name.StartsWith(Indexer, StringComparison.Ordinal) && name.EndsWith(']') ? Indexer
            : name.Length > 1 && name[0] == '~' ? name
            : null;

        return spaced is not null ? Made(name, selector: null, [HeldForm.Written(spaced)], spellings)
            : Setter(name) is { } setter ? Of(setter, spellings)
            : holder is { Length: > 0 } ? Unnamed(name, holder, typed, spellings)
            : Of(name, spellings);
    }

    /// <summary>
    /// What <paramref name="name"/>, written after its type <paramref name="holder"/>, is looked for by (<see cref="Named"/>): as
    /// the unnamed constructor its language calls by its type's name, as a member of that name, or - where nothing says which
    /// (<paramref name="typed"/> null) - both, the file searched deciding (<see cref="OfFile(string, CodeText)"/>).
    /// </summary>
    private static GraphSitesSearch Unnamed(string name, string holder, bool? typed, IEnumerable<string> spellings)
    {
        var dotted = HeldForm.Written($"{holder}.{name}");
        UnnamedForms forms = new(name, [HeldForm.Written($"{holder}("), dotted], [dotted, HeldForm.Written($"{holder}::{name}"), HeldForm.Whole(name)]);

        return typed switch
        {
            true => Made(name, selector: null, forms.Typed, spellings),
            false => Made(name, selector: null, forms.Member, spellings),
            null => Made(name, selector: null, [.. forms.Typed, .. forms.Member.Skip(1)], spellings, forms),
        };
    }

    /// <summary>
    /// The forms a name a language gives a constructor its source calls by its type's name alone is held in, as that
    /// language's (<paramref name="Typed"/>) and as a member of that name in any other (<paramref name="Member"/>).
    /// </summary>
    /// <param name="Name">The name.</param>
    /// <param name="Typed">Its forms as that language's unnamed constructor.</param>
    /// <param name="Member">Its forms as a member of that name.</param>
    private sealed record UnnamedForms(string Name, IReadOnlyList<HeldForm> Typed, IReadOnlyList<HeldForm> Member)
    {
        /// <summary>The same, <paramref name="form"/> one more of each.</summary>
        public UnnamedForms Adding(HeldForm form) => this with { Typed = [.. Typed, form], Member = [.. Member, form] };

        /// <summary>The same, each form folded by <paramref name="names"/>' fold (<see cref="HeldForm.Folded"/>).</summary>
        public UnnamedForms Folded(NameCase names) => this with { Typed = [.. Typed.Select(form => form.Folded(names))], Member = [.. Member.Select(form => form.Folded(names))] };
    }

    /// <summary>
    /// The name a source writes the setter <paramref name="name"/> by - Dart's and JavaScript's <c>current=</c>, as the graph
    /// names one - without its <c>=</c>; null where it names no setter. The one owner of how a setter is written: what a text is
    /// searched for, and what a written name names among a file's declarations (<see cref="CodebaseGraphQueries.FileDeclarations"/>).
    /// </summary>
    /// <param name="name">A name, its last place a setter's or not.</param>
    internal static string? Setter(string name)
        => name.Length > 1 && name[^1] == '=' && CodebaseGraphQueries.WordCharacter(name[^2]) ? name[..^1] : null;

    private static GraphSitesSearch Made(string word, string? selector, IReadOnlyList<HeldForm> words, IEnumerable<string>? spellings, UnnamedForms? unnamed = null)
    {
        var spelt = new HashSet<string>(StringComparer.Ordinal);

        foreach (var spelling in selector is null ? spellings ?? [] : [])
        {
            if (!spelling.Contains(Separator, StringComparison.Ordinal))
            {
                throw new ArgumentException($"'{spelling}' is no key path as an environment variable writes one: it holds no '{Separator}'.", nameof(spellings));
            }

            if (spelling != word)
            {
                spelt.Add(spelling);
            }
        }

        return new GraphSitesSearch(word, selector, words, spelt, unnamed: unnamed);
    }

    /// <summary>The word the data is looked for by.</summary>
    public string Word { get; }

    /// <summary>Whether <paramref name="character"/>, beside a selector's bare name, parts it from the rest of a class list: white space or a quote mark.</summary>
    private static bool ClassListEdge(char character) => char.IsWhiteSpace(character) || character is '"' or '\'' or '`';

    /// <summary>The bare name of the selector <see cref="Word"/> is written as (<see cref="CodebaseGraphQueries.SelectorName"/>), searched as a class list writes it too; null where it is none.</summary>
    public string? Selector { get; }

    /// <summary>The key paths the data names, each as an environment variable writes it, that a value or a line is asked whether it holds whole beside the word: key paths alone, each holding a double underscore.</summary>
    public IReadOnlyCollection<string> Spellings => _spellings;

    /// <summary>
    /// Whether <paramref name="text"/> - a literal's value, a line - holds the data: its word as the word is looked for, or one
    /// of its key paths whole - each edge of it that is a word character beside the text's start or end or a character that
    /// is none, as <see cref="GraphWord.Whole"/> reads a word - found by one pass over the text for every key path at once
    /// (<see cref="EdgedRuns"/>), however they overlap: work linear in the text and the key paths.
    /// </summary>
    /// <param name="text">A literal's value, or a line.</param>
    /// <exception cref="InvalidOperationException">The search is not decided by the file it is asked of (<see cref="Decided"/>).</exception>
    public bool Holds(string text) => HeldIn(text) is not null;

    /// <summary>
    /// Whether the search's forms are decided - every search but one of a name a language gives a constructor its source calls by
    /// its type's name, asked where no node said whose it is, whose forms only the file searched decides between: such a search
    /// answers no text itself (<see cref="Holds"/>, <see cref="HeldIn(string)"/>), and only the search <see cref="OfFile(string, CodeText)"/> makes
    /// of it for a file does, so no caller asks it of a text with both readings held at once.
    /// </summary>
    public bool Decided => _unnamed is null;

    /// <summary>What of the data <paramref name="text"/> holds (<see cref="Holds"/>), the text's own span of it, an operator's name with the white space it stands with there; null where it holds none.</summary>
    /// <param name="text">A literal's value, or a line; a file's whole text is asked by every search of it together (<see cref="HeldIn(CodeText, IReadOnlyList{GraphSitesSearch})"/>).</param>
    /// <exception cref="InvalidOperationException">The search is not decided by the file it is asked of (<see cref="Decided"/>).</exception>
    public string? HeldIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Undecided();

        return (_folding is { } names ? _alone.Value.In(new FoldedText<SpanText>(new SpanText(text), names)) : _alone.Value.In(new SpanText(text)))[0];
    }

    /// <summary>
    /// The search compared as <paramref name="names"/> compares a language's names: where it compares any by its fold
    /// (<see cref="NameCase.IgnoresAny"/>) - a text says no name's kind - every form and key path folded by it and a text searched
    /// seen by it (<see cref="FoldedText{T}"/>: without regard to case, and Nim's underscores within a name left out), what it
    /// holds said as the text writes it; else this search.
    /// </summary>
    /// <param name="names">How the language of the text searched compares its names (<see cref="NameCase.OfFile"/>).</param>
    public GraphSitesSearch ComparedAs(NameCase names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return !names.IgnoresAny || _folding is not null ? this
            : new GraphSitesSearch(Word, Selector, [.. _words.Select(form => form.Folded(names))], new HashSet<string>(_spellings.Select(names.Fold), StringComparer.Ordinal), names, _unnamed?.Folded(names));
    }

    /// <summary>
    /// The search as the file <paramref name="path"/> is read, as its name says what it is - the one place a search is read by
    /// the file it is asked of: a name a language gives a constructor its source calls by its type's name alone, asked where no
    /// node said whose it is, searched as that language's where a reading of it claims the file
    /// (<see cref="ICodeGraphExtractor.UnnamedConstructor"/>) and as a member of that name in any other; and compared as the
    /// file's language compares its names (<see cref="ComparedAs"/>, <see cref="NameCase.OfFile"/>).
    /// Each such search is made once, kept by the decision it read a file by, and handed back for every file read the same way
    /// (<see cref="_ofFiles"/>): the forms and the key paths are folded, and their search built, once a decision, never once a
    /// file - work linear in the files and the key paths.
    /// </summary>
    /// <param name="path">The file searched, relative to the tree's root.</param>
    /// <param name="text">The file's text, its first line read for what runs a file its name says no language of; null where it is not read.</param>
    public GraphSitesSearch OfFile(string path, CodeText? text = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        return OfFile(new SearchedFile(path, text));
    }

    /// <summary>The search as <paramref name="file"/> is read (<see cref="OfFile(string, CodeText)"/>): what the file says of itself told once, however many searches are read by it.</summary>
    /// <param name="file">The file searched.</param>
    internal GraphSitesSearch OfFile(SearchedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (_literal)
        {
            return this;
        }

        bool? typed = _unnamed is { } unnamed ? file.NamesUnnamed(unnamed.Name) : null;
        var names = file.Names;

        if (typed is null && (!names.IgnoresAny || _folding is not null))
        {
            return this;
        }

        return _ofFiles.GetOrAdd((typed, names), decided =>
        {
            var read = decided.Typed is { } typedForms ? new GraphSitesSearch(Word, Selector, typedForms ? _unnamed!.Typed : _unnamed!.Member, _spellings, _folding) : this;
            return read.ComparedAs(decided.Names);
        });
    }

    /// <summary>Refuses a search whose forms only the file searched decides (<see cref="Decided"/>).</summary>
    private void Undecided()
    {
        if (_unnamed is not null)
        {
            throw new InvalidOperationException(
                $"'{_unnamed.Name}' is searched as its language's unnamed constructor or as a member of that name, which only the file searched decides: ask the search the file makes of it (OfFile).");
        }
    }
}
