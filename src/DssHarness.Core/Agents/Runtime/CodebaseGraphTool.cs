using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>What an agent asks the codebase graph.</summary>
public enum GraphOp
{
    /// <summary>Every use of one or several declarations, by file.</summary>
    Uses,

    /// <summary>The nodes that match a query, best first.</summary>
    Find,

    /// <summary>A node's card and its edges grouped by kind.</summary>
    Node,

    /// <summary>The nodes reached from a node over one relation.</summary>
    Related,

    /// <summary>A directory's files with their languages, lines, tests and top declarations; a file's or a type's declarations; or the repository's.</summary>
    Outline,

    /// <summary>A node's place: what it is declared in, its siblings and members, the declarations beside it, its callers and callees.</summary>
    Around,

    /// <summary>What a change of a node reaches - its callers at every distance, overrides, implementations, dispatchers, derived types - and the tests that reach any of them, each with its path.</summary>
    Impact,

    /// <summary>The exact lines of nodes, read fresh.</summary>
    Body,

    /// <summary>Every place that decides data: what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal that holds it and every key it names.</summary>
    Sites,

    /// <summary>A node's lines replaced where its hash is unchanged.</summary>
    Edit,

    /// <summary>The narrowing of reads lifted for a file for the rest of the step.</summary>
    WholeFile,

    /// <summary>A page of the step's context pack, by its number: every page, from page 1, where its first message pushed none.</summary>
    Pack,

    /// <summary>A page of the codebase changes the step's message began, by its number.</summary>
    Changes,

    /// <summary>A page of the run's repository map, by its number: every page, from page 1, where its first message pushed none.</summary>
    Map,
}

/// <summary>What answering a <c>graph</c> call left: the text given to the model, how it ended, and the file a write touched.</summary>
/// <param name="Text">The answer, as the model reads it.</param>
/// <param name="Outcome">Whether it answered, refused a misuse, was refused by the policy, or wrote.</param>
/// <param name="Path">The file a write touched, or the policy refused, relative to the tree; null otherwise.</param>
/// <param name="Denied">The policy's refusal, where it refused the call.</param>
public sealed record GraphToolAnswer(string Text, GraphToolOutcome Outcome, string? Path = null, AgentPolicyAnswer.Denied? Denied = null)
{
    /// <summary>The nodes the call asked about, served and edited - what the step's working set is made of - and those a pack's page it gave listed, which it is not made of.</summary>
    public GraphToolFacts Facts { get; init; } = GraphToolFacts.None;

    /// <summary>
    /// The files the call leaves viewed, relative to the tree - those whose lines the page given served, and the one an
    /// edit wrote - each with the digest of the bytes the page's lines were read from, or the edit wrote: what the runtime
    /// records as the view of each for its edit check, as a <c>view_file</c> records the bytes it read. A page read from a
    /// kept result leaves the file as page 1 read it, so an edit made from stale lines is refused as changed since viewed.
    /// </summary>
    public IReadOnlyList<GraphFileRead> Viewed { get; init; } = [];

    /// <summary>
    /// The escape a <c>wholeFile</c> that lifted the narrowing of reads made, <see cref="GraphEscapeLine.Stated"/> with the
    /// agent's reason - its file by the path the view holds it at, with the lines and the tokens the view read it as; null
    /// for every other call.
    /// </summary>
    public GraphEscapeLine? Escape { get; init; }

    /// <summary>
    /// The pages of the answer, where it was asked as pages: its page and its pages, the whole answer's exact total and
    /// the entries this page gave - what the <c>query-codebase-graph</c> verb's document answers; null where the call was
    /// no answered ask of the graph.
    /// </summary>
    public GraphPageAnswer? Paging { get; init; }

    /// <summary>What the answer may miss, a line each, as its text says it: code that may name what was asked of and is not bound, with why and what to do. None where it is whole, and on a page read of what an earlier one kept, whose text says it; null where nothing was answered - a misuse, a page past the last, a symbol no node is.</summary>
    public IReadOnlyList<string>? NotBound { get; init; }

    /// <summary>
    /// The page past the first of an answer this answer gave, by the key of the ask the tool keeps the answer under, made by
    /// the one maker of such a page for every operation (<see cref="CodebaseGraphTool.PageOfAsk"/>): the one key a run counts
    /// its graph pages by; null for a first page, a refusal and anything that is no page of an answer.
    /// </summary>
    public GraphPageAsk? PageOf { get; init; }
}

/// <summary>
/// The nodes one <c>graph</c> call used, each by its id: those it asked about by name - <c>node</c>, <c>related</c>,
/// <c>around</c>, <c>impact</c> and <c>body</c> - those whose lines it served, and the one an <c>edit</c> wrote, with the
/// lines it wrote; and, apart from them, those a <c>pack</c> answer listed without serving them (<see cref="Listed"/>).
/// </summary>
/// <param name="Asked">The nodes it asked about, in the order it named them.</param>
/// <param name="Served">The nodes a line of which a <c>body</c>'s answer gave, in order.</param>
/// <param name="Edited">The node an <c>edit</c> wrote, by the id it had; none where it wrote none.</param>
/// <param name="Wrote">The lines an <c>edit</c> wrote, as the file stood once it had; null where it wrote none.</param>
/// <param name="Hits">How many text hits the answer added where the graph bound nothing and was not sure.</param>
public sealed record GraphToolFacts(IReadOnlyList<string> Asked, IReadOnlyList<string> Served, IReadOnlyList<string> Edited, GraphWrittenLines? Wrote = null, int Hits = 0)
{
    /// <summary>A call that used no node.</summary>
    public static GraphToolFacts None { get; } = new([], [], []);

    /// <summary>
    /// The nodes the page of the context pack a <c>pack</c> answer gave lists, by id, each once, in the order it lists
    /// them (<see cref="GraphTextPage.Nodes"/>): a line of each, never its lines - so no use of any, and the working set
    /// counts none of them - kept so the step's figures say how many of the pages it pulled it then used
    /// (<c>pulled.pack.used</c>); none for every other call.
    /// </summary>
    public IReadOnlyList<string> Listed { get; init; } = [];
}

/// <summary>The lines one <c>edit</c> wrote: what a node's new text is matched to the nodes it declares by, whatever they are called now.</summary>
/// <param name="Path">The file, relative to the tree, as the view names it.</param>
/// <param name="Start">The first line written, from 1, as the file stood once it had.</param>
/// <param name="Count">How many lines it wrote; none where its text was empty.</param>
/// <param name="Hash">
/// Their hash, as a node's is (<see cref="CodeGraphIds.HashOf"/> of <see cref="CodeGraphIds.Digest(IReadOnlyList{string}, int, int)"/>,
/// spelt as its owner tells a digest's first digits, <see cref="FileContentHash.SpellsPrefix"/>): what tells them where a
/// later write moved them; null where it wrote none.
/// </param>
/// <param name="LineHashes">
/// Each line's hash, as a node's of that one line is, one after another in their order (<see cref="CodeGraphIds.LineHashes"/>):
/// what a later read of the file finds them by, in time linear in the file and in them, before their hash tells them; null
/// where it wrote none, and on a line an earlier build wrote, whose lines are then taken where it wrote them.
/// </param>
public sealed record GraphWrittenLines(string Path, int Start, int Count, string? Hash = null, string? LineHashes = null)
{
    /// <summary>
    /// The <paramref name="count"/> lines an edit wrote at line <paramref name="start"/> of <paramref name="path"/>, named
    /// by their hash and each line's as <paramref name="lines"/> - the file as the edit left it - holds them; named by
    /// neither where it wrote none or the file does not reach them.
    /// </summary>
    /// <param name="path">The file, relative to the tree, as the view names it.</param>
    /// <param name="start">The first line written, from 1.</param>
    /// <param name="count">How many lines it wrote.</param>
    /// <param name="lines">The file's lines as the edit left it.</param>
    public static GraphWrittenLines Of(string path, int start, int count, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return count > 0 && start >= 1 && start + count - 1 <= lines.Count
            ? new(path, start, count, CodeGraphIds.HashOf(CodeGraphIds.Digest(lines, start, start + count - 1)), CodeGraphIds.LineHashes(lines, start, start + count - 1))
            : new(path, start, count);
    }

    /// <summary>Why the lines do not read as an edit's, or null where they do.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "an edit names the file it wrote"
            : Start < 1 || Count < 0 ? "an edit's lines start at line 1 at the earliest, and are never fewer than none"
            : Hash is not null && (Count == 0 || Hash.Length != CodeGraphIds.HashLength || !FileContentHash.SpellsPrefix(Hash))
                ? $"an edit's lines are named by a hash, the first {CodeGraphIds.HashLength.ToString(CultureInfo.InvariantCulture)} characters of their digest, and no lines by none"
            : LineHashes is not null && (Hash is null || LineHashes.Length != (long)Count * CodeGraphIds.HashLength || !EachSpelt(LineHashes))
                ? "an edit's lines are each named by a hash, one after another, as many as it wrote, beside the hash of them all"
            : null;

    /// <summary>Whether each <see cref="CodeGraphIds.HashLength"/> characters of <paramref name="hashes"/> are spelt as a line's hash: a digest's first digits.</summary>
    private static bool EachSpelt(string hashes)
    {
        for (var at = 0; at < hashes.Length; at += CodeGraphIds.HashLength)
        {
            if (!FileContentHash.SpellsPrefix(hashes.AsSpan(at, CodeGraphIds.HashLength)))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// One page of a repository map the <c>graph</c> tool was asked for, as its serving reads it from where the map is kept:
/// the page's text, and how many pages the map holds - which a page past the last is refused by, as any answer's is.
/// </summary>
/// <param name="Pages">How many pages the map holds; 0 where the page could not be read.</param>
/// <param name="Text">The page's text; null where the page is past the last, or could not be read.</param>
/// <param name="Why">Why the page could not be read, where it could not; null otherwise.</param>
public sealed record GraphMapPage(int Pages, string? Text, string? Why = null);

/// <summary>What became of a <c>graph</c> call.</summary>
public enum GraphToolOutcome
{
    /// <summary>It answered.</summary>
    Answered,

    /// <summary>It was a misuse - an operation not given, a member it does not read, one it needs missing - answered with a usage line.</summary>
    Usage,

    /// <summary>The step's policy refused the write an <c>edit</c> asked for, as it refuses <c>replace_in_file</c>.</summary>
    Refused,

    /// <summary>An <c>edit</c> wrote the file its node is in.</summary>
    Wrote,
}

/// <summary>
/// What a whole read of one file is under the narrowing of reads (<c>graphReads: narrow</c>): answered with the file's
/// outline in its place; allowed as an escape <c>lowConfidence</c>, with why the graph is not sure of the file; or allowed
/// plainly.
/// </summary>
/// <param name="Narrowed">Whether the read is answered with the file's outline in its place.</param>
/// <param name="Text">
/// Where it is narrowed, the line the model reads first, saying what it is given and how to read the file's lines -
/// followed by the outline itself where <see cref="CodebaseGraphTool.WholeReadAsync"/> answers it; where it is an escape,
/// why the graph is not sure of the file.
/// </param>
/// <param name="Escape">The escape that lets the read - <see cref="GraphEscapeLine.LowConfidence"/> - or null where it is narrowed or needs none.</param>
/// <param name="Path">The file, by the path the view holds it at, where it is narrowed or let by as an escape - what its line records it as; null where the read passes plainly.</param>
public sealed record GraphWholeRead(bool Narrowed, string Text, string? Escape, string? Path = null)
{
    /// <summary>A read that passes plainly: not narrowed, no escape to record.</summary>
    public static GraphWholeRead Passed { get; } = new(Narrowed: false, string.Empty, null);
}

/// <summary>
/// The one tool <c>graph</c>, over the lookups of <see cref="CodebaseGraphQueries"/>: its operations - <c>find</c>,
/// <c>node</c>, <c>related</c>, <c>outline</c>, <c>around</c>, <c>impact</c>, <c>body</c>, <c>sites</c>, <c>edit</c> and
/// <c>wholeFile</c> - the same on every
/// client, each answering in pages of whole entries with a line range and a hash on every node, and a text search where the
/// graph bound nothing and is not sure; and <c>pack</c>, <c>changes</c> and <c>map</c>, the later pages of the context pack, of the codebase
/// changes a step's message began and of the repository map, where they go on past it. The schema a step is given holds
/// only the operations it may use. No step opens it: the tool
/// runtime's table does not hold it. The <c>query-codebase-graph</c> verb runs its read operations by hand.
/// </summary>
/// <remarks>
/// It answers from the view it was handed, and reads a body or an edit's file fresh itself, so a node that moved since is
/// told by its hash. Where it is handed <c>checkAgain</c>, the files of the moved nodes an answer serves are checked again
/// before it is served - every one of a call's in one check (<see cref="ExtractedAgainAsync"/>), never a check a file - and
/// an edit's file after it is written, and the tool answers from the view that gives from then on; after a write or a
/// command of another tool's, the sync that follows it hands the tool the view it left (<see cref="RefreshAsync"/>,
/// <see cref="AfterWrites.SyncGraphAsync"/>). A path it is given is the file the view holds by the tree's own rule of
/// case: the one file the view holds in another case where the tree's file system finds a name in any case.
/// </remarks>
/// <param name="queries">The indexed view it answers from.</param>
/// <param name="files">The one search a text fallback runs, as <c>search_files</c> runs it, and the one way a body is read fresh and an edit written.</param>
/// <param name="fileSystem">Looks a body's file up.</param>
/// <param name="places">
/// What it may read and write, decided as the runtime's file tools' places are (<see cref="CodebaseGraphService.PlacesOf"/>):
/// the tree alone, the policy of the agent it serves where it serves one, and never what no graph lists. A node of a file it
/// may not read is left out, and counted; and a body's file, once opened, and an edit's landing are decided again by it where
/// they stand - so a file of the view that became a link since the view was read, or lies along one, is never read or written
/// through to a place it refuses, out of the tree or in it.
/// </param>
/// <param name="checkAgain">
/// Checks files again by their paths relative to the tree - every one given in one check, so what a call checks again costs
/// the files it names and one view - and answers the view it leaves, with what holds each view the tool takes in place of
/// the one before - a check's, a sync's (<see cref="RefreshAsync"/>) - while it is the one answered from, its owner's, who
/// disposes it as it ends: given together, so each view taken lets go of the graph once a later one takes its place or its
/// owner ends; null where nothing may be synced (the verb), where no view is taken in place of the given one.
/// </param>
/// <param name="near">
/// How near each node is to the work the tool serves, which breaks a tie in <c>find</c> - read at each <c>find</c>, so a tool
/// held for a whole chat follows its last message (a step's or a message's context pack gives it); null where there is
/// no work, or it says none.
/// </param>
/// <param name="pages">
/// Where the page that computes an answer of more than one page keeps its whole result - the conversation's
/// <c>graph-pages</c> directory, a step's or a side-task's - so its later pages, and a resumed or continued
/// conversation's, are pages of that one result; null where none is kept (the verb).
/// </param>
/// <param name="mask">
/// The secrets of the run the tool serves: a result of more than one page is masked by them as it is computed, before it
/// is paged and kept, so its pages and what the conversation's records keep of it hold none, as every answer the run is
/// given holds none (<see cref="AgentToolRuntime"/>); null where the tool serves a person's own view (the verb).
/// </param>
/// <param name="pack">
/// The pages of the step's context pack, read at each <c>pack</c> - every page, from page 1, where its first message pushed
/// none - a side-task's following its last message's pack; null, or answering null, where it has none.
/// </param>
/// <param name="changes">The pages of the codebase changes the step's message began, read at each <c>changes</c>; null, or answering null, where it was told none.</param>
/// <param name="map">A page of the run's repository map, read at each <c>map</c> by its number, the map made where none was yet - every page, from page 1, where its first message pushed none; null, or answering none, where it was given no map.</param>
/// <param name="charsetsOf">Gives what says the character set of the files of the view's tree, by their paths, for one call (<see cref="ICodebaseGraphService.CharsetsOf"/>); null where a file is read in the one the view read it in.</param>
public sealed partial class CodebaseGraphTool(
    CodebaseGraphQueries queries,
    AgentFiles files,
    IFileSystem fileSystem,
    DecidedPlaces places,
    CodebaseGraphCheckAgain? checkAgain = null,
    Func<GraphNearness?>? near = null,
    GraphPageStore? pages = null,
    Execution.ILineMask? mask = null,
    Func<GraphTextPages?>? pack = null,
    Func<GraphTextPages?>? changes = null,
    Func<int, CancellationToken, Task<GraphMapPage>>? map = null,
    Func<Func<string, Func<CharacterSet?>?>>? charsetsOf = null)
{
    /// <summary>
    /// The most characters an answer holds (<see cref="PageRoom.GraphAnswer"/>): its pages hold whole entries within it
    /// (<see cref="GraphPages"/>), and an entry wider than a page's room is given in pieces, a page each, each marked where
    /// it goes on.
    /// </summary>
    public const int MostCharacters = PageRoom.GraphAnswer;

    /// <summary>The results a page of <c>find</c> holds.</summary>
    public const int FindLines = 20;

    /// <summary>The edges a page of <c>node</c> holds of each kind.</summary>
    public const int NodeLinesAKind = 15;

    /// <summary>The nodes a page of <c>related</c> holds.</summary>
    public const int RelatedLines = 60;

    /// <summary>The declarations a page of <c>outline</c> holds.</summary>
    public const int OutlineLines = 400;

    /// <summary>The lines a page of <c>body</c> holds, all its symbols together.</summary>
    public const int BodyLines = 600;

    /// <summary>The hits a page of the text fallback holds of each word it searched, a section of its own in every operation's answer, a body's among them.</summary>
    public const int TextHits = 20;

    /// <summary>The names of the operations, as <c>op</c> says them.</summary>
    private static readonly IReadOnlyDictionary<GraphOp, string> Names = new Dictionary<GraphOp, string>
    {
        [GraphOp.Uses] = "uses",
        [GraphOp.Find] = "find",
        [GraphOp.Node] = "node",
        [GraphOp.Related] = "related",
        [GraphOp.Outline] = "outline",
        [GraphOp.Around] = "around",
        [GraphOp.Impact] = "impact",
        [GraphOp.Body] = "body",
        [GraphOp.Sites] = "sites",
        [GraphOp.Edit] = "edit",
        [GraphOp.WholeFile] = "wholeFile",
        [GraphOp.Pack] = "pack",
        [GraphOp.Changes] = "changes",
        [GraphOp.Map] = "map",
    };

    private readonly AgentFiles _files = files ?? throw new ArgumentNullException(nameof(files));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly DecidedPlaces _places = places ?? throw new ArgumentNullException(nameof(places));
    private readonly SemaphoreSlim _editing = new(1, 1);
    private readonly GraphPageStore? _pages = pages;

    /// <summary>The pages of each result the store holds, laid out once (<see cref="GraphPages.Lay"/>), by the result: a later page is given from its layout, never filled again.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphPageKept, PageLayout<GraphEntry>> _layouts = new();
    private readonly Execution.ILineMask? _mask = mask;
    private readonly CodebaseGraphQueries _given = queries ?? throw new ArgumentNullException(nameof(queries));

    /// <summary>What the owner's tools know of the tree since the view was made: shared with every other tool of the owner's, as the view is.</summary>
    private readonly CodebaseGraphSince _since = checkAgain?.Held.Since ?? new();

    /// <summary>How the tree's file system compares names, as it answers for itself: asked once, the tree being the tool's for its life.</summary>
    private StringComparison? _case;

    /// <summary>The read operations, which a step with the <c>read</c> capability and the verb are given.</summary>
    public static IReadOnlyList<GraphOp> Read { get; } = [GraphOp.Uses, GraphOp.Find, GraphOp.Node, GraphOp.Related, GraphOp.Outline, GraphOp.Around, GraphOp.Impact, GraphOp.Body, GraphOp.Sites];

    /// <summary>
    /// The view the tool answers from now: the one it was handed, or the one taken in its place since - its last check's of
    /// the files it asked again, or the one a sync after a write or a writing runner handed it (<see cref="RefreshAsync"/>),
    /// whichever came last and whichever of the owner's tools it came by, each held by the owner's holder (<see cref="CodebaseGraphCheckAgain.Held"/>).
    /// </summary>
    public CodebaseGraphQueries Queries => checkAgain?.Held.Last ?? _given;

    /// <summary>The name <c>op</c> says <paramref name="op"/> by.</summary>
    /// <param name="op">An operation.</param>
    public static string NameOf(GraphOp op) => Names[op];

    /// <summary>The operation <c>op</c> says by <paramref name="name"/>; null for a name it says none by.</summary>
    /// <param name="name">The name, as an input's <c>op</c> spells it.</param>
    public static GraphOp? OpOf(string name)
    {
        foreach (var (op, said) in Names)
        {
            if (string.Equals(said, name, StringComparison.Ordinal))
            {
                return op;
            }
        }

        return null;
    }

    /// <summary>
    /// The operations a step - or a side-task - is given: the read ones always, <c>edit</c> where it may write,
    /// <c>wholeFile</c> where its reads are narrowed, <c>pack</c> where its context pack has a page its first message
    /// does not hold - every page, from page 1, where none was pushed - <c>changes</c> where the codebase changes it is
    /// told go on past its message's, and <c>map</c> wherever there is a repository map: every page of it, from page 1,
    /// for nothing given the tool is pushed the map - the one rule of it, the steps' and the side-task's alike.
    /// </summary>
    /// <param name="write">Whether the step has the <c>write</c> capability.</param>
    /// <param name="narrow">Whether the step's reads are narrowed (<c>graphReads: narrow</c>).</param>
    /// <param name="pack">Whether the step's context pack has a page its first message does not hold.</param>
    /// <param name="changes">Whether the codebase changes the step is told have a page after its message's.</param>
    /// <param name="map">Whether the step's tool serves a repository map, made already or once it is asked.</param>
    public static IReadOnlySet<GraphOp> Operations(bool write, bool narrow, bool pack = false, bool changes = false, bool map = false)
    {
        var ops = new HashSet<GraphOp>(Read);

        if (write)
        {
            ops.Add(GraphOp.Edit);
        }

        if (narrow)
        {
            ops.Add(GraphOp.WholeFile);
        }

        if (pack)
        {
            ops.Add(GraphOp.Pack);
        }

        if (changes)
        {
            ops.Add(GraphOp.Changes);
        }

        if (map)
        {
            ops.Add(GraphOp.Map);
        }

        return ops;
    }

    /// <summary>
    /// The most lines a file may hold and a whole read of it still pass the narrowing: a longer one the view holds as
    /// parsed is answered with its outline in its place (<c>graphReads: narrow</c>, <see cref="WholeReadAsync"/>).
    /// </summary>
    public const int NarrowLines = 200;

    /// <summary>
    /// The files whose narrowing a <c>wholeFile</c> lifted, each once, for the rest of the step: read by every narrowed read
    /// and written by a <c>wholeFile</c> on whichever thread serves it - Claude Code's served calls run beside its own reads.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _lifted = new(StringComparer.Ordinal);

    /// <summary>
    /// What a whole read of the file at <paramref name="path"/> of <paramref name="lines"/> lines is under the narrowing
    /// (<c>graphReads: narrow</c>): narrowed - answered with its outline, the line said first saying how to read its lines
    /// (<see cref="WholeReadAsync"/>) - where the view holds the file as parsed and it is over <see cref="NarrowLines"/>
    /// lines; or allowed, an escape <c>lowConfidence</c> with why where the graph is not sure of it, plainly where the view
    /// does not hold it as parsed, it is short enough, or a <c>wholeFile</c> lifted it.
    /// </summary>
    /// <param name="path">The file, relative to the tree, as the reader spells it.</param>
    /// <param name="lines">How many lines the file holds, as the reader read it.</param>
    public GraphWholeRead WholeRead(string path, int lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (Narrowable(path) is not { } held)
        {
            return GraphWholeRead.Passed;
        }

        if (Queries.UnsureOfFile(held) is { } why)
        {
            return new GraphWholeRead(Narrowed: false, why, GraphEscapeLine.LowConfidence, held);
        }

        return lines > NarrowLines
            ? new GraphWholeRead(
                Narrowed: true,
                $"'{ReportText.Printable(held)}' is {lines.ToString(CultureInfo.InvariantCulture)} lines and in the codebase graph, so its outline is given in place of the whole file: read the lines you need with start_line and end_line, or the file a page at a time with page, ask graph's body for a declaration by its name, or, if you need the file whole, say why with graph's wholeFile",
                null,
                held)
            : GraphWholeRead.Passed;
    }

    /// <summary>Whether a <c>wholeFile</c> lifted the narrowing of the file at <paramref name="path"/> for the rest of the step.</summary>
    /// <param name="path">The file, relative to the tree, as the reader spells it.</param>
    public bool Lifted(string path) => Held(path) is { } held && _lifted.ContainsKey(held);

    /// <summary>The path the view holds a parsed file at that <paramref name="path"/> names, where no <c>wholeFile</c> lifted it; null otherwise.</summary>
    private string? Narrowable(string path)
        => Held(path) is { } held && Queries.Parsed(held) && !_lifted.ContainsKey(held) ? held : null;

    /// <summary>
    /// The path the view holds the file <paramref name="path"/> names at, by the tree's own rule of case: as given, or the one
    /// file the view holds in another case where the tree's file system finds a name in any case; null where it holds none.
    /// </summary>
    private string? Held(string path) => Held(Queries, path);

    /// <summary>The path <paramref name="view"/> holds the file <paramref name="path"/> names at, as <see cref="Held(string)"/> reads it of the view the tool answers from now.</summary>
    private string? Held(CodebaseGraphQueries view, string path)
        => view.HeldPath(path, _case ??= _places.Paths.ComparisonIn(view.Tree));

    /// <summary>
    /// The members each operation reads beside <c>op</c>, and of them those it needs. A read takes <c>page</c>; a write
    /// does not - an <c>edit</c>'s answer and a <c>wholeFile</c>'s are one page, said after the write, never paged - so a
    /// <c>page</c> given to one is refused before anything is written.
    /// </summary>
    /// <param name="op">An operation.</param>
    public static (IReadOnlyList<string> Reads, IReadOnlyList<string> Needs) Members(GraphOp op) => op switch
    {
        GraphOp.Uses => (["symbols", "also", "path", "page"], ["symbols"]),
        GraphOp.Find => (["query", "kind", "path", "page"], ["query"]),
        GraphOp.Node => (["symbol", "path", "page"], ["symbol"]),
        GraphOp.Related => (["symbol", "relation", "depth", "path", "page"], ["symbol", "relation"]),
        GraphOp.Outline => (["path", "symbol", "page"], []),
        GraphOp.Around => (["symbol", "page"], ["symbol"]),
        GraphOp.Impact => (["symbol", "path", "page"], ["symbol"]),
        GraphOp.Body => (["symbols", "full", "page"], ["symbols"]),
        GraphOp.Sites => (["data", "page"], ["data"]),
        GraphOp.Edit => (["symbol", "hash", "text"], ["symbol", "hash", "text"]),
        GraphOp.WholeFile => (["path", "reason"], ["path", "reason"]),
        GraphOp.Pack or GraphOp.Changes or GraphOp.Map => (["page"], ["page"]),
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "Not an operation of the graph tool."),
    };

    /// <summary>The schema of the <c>graph</c> input made for a step given <paramref name="ops"/>: <c>op</c> an enumeration of them alone, the members they read optional, nothing else taken.</summary>
    /// <param name="ops">The operations the step may use.</param>
    public static string Schema(IReadOnlySet<GraphOp> ops)
    {
        ArgumentNullException.ThrowIfNull(ops);

        var given = Ordered(ops).ToList();
        var properties = new JsonObject
        {
            ["op"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray([.. given.Select(op => (JsonNode)Names[op])]),
                ["description"] = "What to ask of the graph.",
            },
        };

        foreach (var described in Described())
        {
            var readers = given.Where(op => Members(op).Reads.Contains(described.Name)).Select(op => Names[op]).ToList();

            if (readers.Count == 0)
            {
                continue;
            }

            var member = described.Schema();
            member["description"] = $"{string.Join(", ", readers)}: {described.Description}";
            properties[described.Name] = member;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray("op"),
            ["additionalProperties"] = false,
        }.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// What the model is told the tool does, for a step given <paramref name="ops"/>: the operations it may use alone, each
    /// by the question it answers, with their bounds - and, where it may use all three, that <c>outline</c>, <c>around</c>
    /// and <c>impact</c> answer in one call what takes many reads and searches.
    /// </summary>
    /// <param name="ops">The operations the step may use.</param>
    public static string Description(IReadOnlySet<GraphOp> ops)
    {
        ArgumentNullException.ThrowIfNull(ops);

        var said = new Dictionary<GraphOp, string>
        {
            [GraphOp.Uses] = "uses - who uses these? every use of all the names you give, in one answer: by file, each declaration that uses one with its own lines, and beneath it every line that does, with what it does - calls, makes, reads (or writes), implements, names - and its text. Read on only where a line is not enough, and then that declaration's lines, never the file. A type is asked with its members, its extension methods and what stands for them through an interface or an override; a quoted text gives the lines that hold it. What no binding tells - comments, texts, files bound to nothing - is counted. path keeps one file's or directory's. With also, only the members that use one of symbols and each of also - which tests call this and that too -, a line each, in the order of its lines, and after them those that reach some only through what they call, with the way. Ask this, once with every name, before you search for a name",
            [GraphOp.Find] = $"find - which nodes have this name? those whose name holds the whole of it: the name itself, then one that begins with it, then one with it inside; where none does, those that hold every word of it - {FindLines} a page",
            [GraphOp.Node] = $"node - what is this node, and what is joined to it? its card; how many references name it, by project, then their lines, by file and by the declaration that makes them; and what it names and is built on, by kind, {NodeLinesAKind} of each a page - path keeps one file's or directory's",
            [GraphOp.Related] = $"related - what does one relation reach from it? one hop off, what calls, uses, references, reads, includes or tests it is given at its lines, as node gives it; the rest by name and lines, further hops by distance - path keeps one file's or directory's. node and related take a declaration outside the repository too, by its name - System.IO.Directory.EnumerateFiles, msvcrt.getwch",
            [GraphOp.Outline] = $"outline - what does this directory, file or type hold? a directory's every file, its subdirectories' too, with its language, its lines, whether it is a test and what it tests, and its top declarations; a file's or a type's declarations, by name and lines; with neither, the repository's; {OutlineLines} a page",
            [GraphOp.Around] = $"around - where does this node stand? what it is declared in - file, namespace, type - its siblings, its members, the declarations just before and after it, its callers and callees, {NodeLinesAKind} of each a page",
            [GraphOp.Impact] = $"impact - what does changing it reach? what calls or makes it at every distance - of a type, any member of it -, what reads, writes or names it, what it overrides and what overrides it, its implementations, dispatchers and derived types, what reads, imports or takes in a file, and every test that reaches any of them, each with the path it reaches by, {RelatedLines} of each a page - path keeps one file's or directory's",
            [GraphOp.Body] = $"body - what are its lines? the lines of the nodes you name, read fresh and numbered, {BodyLines} lines a page",
            [GraphOp.Sites] = $"sites - what decides this data? every place that decides data you name - a symbol (a handle, an id, a path:line or a name), a key path (dotted - a name holding a dot or a bracket quoted in brackets, A[\"B.C\"] or A['B.C'], or its dots as they are, A.B.C, asking of every key it may mean; or as .NET's configuration writes one: A:B, A__B), a rule's selector, a quoted literal or a diagnostic id: what defines, calls, uses, makes, references, inherits, implements or overrides it, every literal that holds it, every key it names - by file, each declaration with every way it decides and the lines; what the graph does not answer of it - files it does not hold, holds unread, no longer holds the extract of or is unsure of, files it outlines, files with a reference of its name it bound to nothing, and for a quoted literal every file - searched by text and said by the coverage lines that end every answer, with one line naming what the languages of its files do not see, 'help {HelpTopicNames.CodebaseGraphLanguages}' saying each",
            [GraphOp.Edit] = "edit - a node's lines replaced where the hash you give is its hash now",
            [GraphOp.WholeFile] = "wholeFile - lifts the narrowing of reads for one file for the rest of the step, with why",
            [GraphOp.Pack] = "pack - a page of your task's context pack - the part of the graph your task and the work before it reach - best first, from page 1 (where your first message holds a codebase part, that is page 1), its last line saying how to ask for the next",
            [GraphOp.Changes] = "changes - a page of the codebase changes your message began, its last line saying how to ask for the next",
            [GraphOp.Map] = "map - a page of the repository map - the tree at a glance: its projects and top directories, then its most central declarations - from page 1, its last line saying where the rest is",
        };

        // Said where the step may use all three: they are what saves the reads and searches an agent would make instead.
        var navigating = ops.Contains(GraphOp.Outline) && ops.Contains(GraphOp.Around) && ops.Contains(GraphOp.Impact)
            ? " Ask before reading or searching files: one call of outline, around or impact answers what takes many file reads and searches, and you then read only the lines it names."
            : string.Empty;

        // What it answers, of what the step may ask it, before how each is asked.
        List<string> answers = [
            .. ops.Contains(GraphOp.Find) || ops.Contains(GraphOp.Node) ? ["where a name is declared"] : Array.Empty<string>(),
            .. ops.Contains(GraphOp.Uses) || ops.Contains(GraphOp.Node) || ops.Contains(GraphOp.Related) ? ["what uses it"] : Array.Empty<string>(),
            .. ops.Contains(GraphOp.Impact) ? ["what a change of it reaches"] : Array.Empty<string>(),
        ];

        return (answers.Count > 0 ? $"Answers {ReportText.Listed(answers, "and")}. " : string.Empty)
            + "Asks the codebase graph of the tree you work in: "
            + string.Join("; ", Ordered(ops).Select(op => said[op]))
            + $". uses, related, outline and sites name each declaration by its name and its lines, a name that begins with a dot being of the type named before it; but for uses they give no code: body gives a declaration's, by its name. Every other node is named with its handle and path:start-end #hash; and every answer of a read is pages of whole entries, a line wider than a page given in pieces marked …: one of more than one page starts with the line 'page k of n' and any page is asked for with page, from 1; an answer with no header holds all of it. Each link of a file its language's own resolver binds - its compiler or type checker - is a reference that resolver bound, never a name, and node's answer says what of a node it could not bind, with why: a doubt, which may reach what no link names. Where nothing is bound for what you ask and the graph is not sure, the answer adds text: lines that hold the name."
            + navigating;
    }

    /// <summary>Runs the <c>graph</c> call <paramref name="input"/> asks, where its operation is among <paramref name="ops"/>.</summary>
    /// <param name="input">The call's input.</param>
    /// <param name="ops">The operations the step may use.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    public async Task<GraphToolAnswer> RunAsync(JsonObject input, IReadOnlySet<GraphOp> ops, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(ops);

        var given = string.Join(", ", Ordered(ops).Select(op => Names[op]));

        if (Str(input, "op") is not { } name)
        {
            return Usage($"op is required: one of {given}");
        }

        if (!Names.Any(pair => pair.Value == name && ops.Contains(pair.Key)))
        {
            return Usage($"op '{ReportText.Printable(name)}' is not one this step may use: {given}");
        }

        var op = Names.Single(pair => pair.Value == name).Key;

        if (Misused(input, op) is { } misused)
        {
            return Usage(misused);
        }

        // What the builds say of their files' character set is read once for the whole call, whatever of it searches and whatever gives lines.
        _charsets.Value = charsetsOf is null ? null : new(charsetsOf);

        return op switch
        {
            GraphOp.Uses => await UsesAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Find => await FindAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Node => await NodeAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Related => await RelatedAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Outline => await OutlineAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Around => await AroundAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Impact => await ImpactAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Body => await BodyAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Sites => await SitesAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Edit => await OneEditAtATimeAsync(input, cancellationToken).ConfigureAwait(false),
            GraphOp.Pack => PageOfAsk(TextPage(pack?.Invoke(), "pack", "context pack", Int(input, "page")!.Value, lists: true), GraphOp.Pack, GraphPageStore.KeyOf(NameOf(GraphOp.Pack), new JsonObject()), Int(input, "page")!.Value),
            GraphOp.Changes => PageOfAsk(TextPage(changes?.Invoke(), "changes", "codebase changes", Int(input, "page")!.Value, lists: false), GraphOp.Changes, GraphPageStore.KeyOf(NameOf(GraphOp.Changes), new JsonObject()), Int(input, "page")!.Value),
            GraphOp.Map => PageOfAsk(MapPage(map is null ? null : await map(Int(input, "page")!.Value, cancellationToken).ConfigureAwait(false), Int(input, "page")!.Value), GraphOp.Map, GraphPageStore.KeyOf(NameOf(GraphOp.Map), new JsonObject()), Int(input, "page")!.Value),
            _ => WholeFile(input),
        };
    }

    /// <summary>
    /// <c>pack</c> and <c>changes</c>: page <paramref name="page"/> of the step's pack or of the changes its message began, as
    /// it was laid whole when it was made, its first and last lines with it - a pack's page saying the nodes it lists
    /// where <paramref name="lists"/> (<see cref="GraphToolFacts.Listed"/>); a page past the last refused with how many
    /// there are, as any answer's is, and a text the step was not given said.
    /// </summary>
    private static GraphToolAnswer TextPage(GraphTextPages? text, string asked, string what, int page, bool lists)
    {
        if (text is null)
        {
            return Usage($"this step was given no {what} to page");
        }

        if (text.Page(page) is { } given)
        {
            return new GraphToolAnswer(given.Text, GraphToolOutcome.Answered) { Facts = lists ? GraphToolFacts.None with { Listed = given.Nodes } : GraphToolFacts.None };
        }

        return Usage(Paging.PastTheLastSaid(page, text.Count, asked, note: null));
    }

    /// <summary>
    /// <c>map</c>: page <paramref name="page"/> of the run's repository map, from page 1 - a step with the tool is pushed none
    /// of it - read from where the run keeps it; a page past the last refused with how many there are, as any answer's is, a map the run was given
    /// none of said, and a page that cannot be read said with why.
    /// </summary>
    /// <param name="read">The page as the run's serving of its map read it; null where the run was given no map.</param>
    /// <param name="page">The page asked, from 1.</param>
    private static GraphToolAnswer MapPage(GraphMapPage? read, int page)
        => read is not { Pages: > 0 }
            ? Usage(read is { Why: { Length: > 0 } why } ? $"the repository map's page {Paging.Number(page)} could not be read: {why}" : "this run was given no repository map to page")
            : read.Text is { } text ? new GraphToolAnswer(text, GraphToolOutcome.Answered)
            : Usage(Paging.PastTheLastSaid(page, read.Pages, "map", note: null));

    private async Task<GraphToolAnswer> FindAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var query = Str(input, "query")!;
        var kind = Str(input, "kind");
        var view = Queries;
        var path = Str(input, "path");

        return await PagedAsync(input, view, GraphOp.Find, new JsonObject { ["query"] = query, ["kind"] = kind, ["path"] = path }, $"find {ReportText.Printable(query)}", async (on, token) =>
        {
            if (Narrow(on, path) is not { } within)
            {
                return new GraphAnswer([NoFileAt(path!)], [], [], [], []);
            }

            var matched = on.Find(query, kind, within.Files, int.MaxValue, 0, near?.Invoke()).Cards;
            var (kept, left) = Readable(matched);

            var unread = on.NotBound.Of(new(null) { Declarations = true, Holds = within.Holds, MayRead = MayRead });

            if (kept.Count > 0)
            {
                return new GraphAnswer([], [Section(null, [.. kept.Select(card => new GraphEntry(GraphLines.Of(card)))], FindLines)], Notes(left), [], []).Partly(unread, 0);
            }

            // A query no node matches is answered by the text search alone: its hits are the answer's entries.
            var searched = await SearchAsync(query, token, within).ConfigureAwait(false);
            return new GraphAnswer([$"no node matched{within.Said}"], [.. searched.SectionsOf(query)], [.. Notes(left), .. searched.NoHitsOf(query), .. searched.Notes], [], []).Partly(unread, 0);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GraphToolAnswer> NodeAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbol = Str(input, "symbol")!;
        var view = Queries;

        if (Resolved(view, symbol) is not { } card)
        {
            return await OutsideAsync(input, view, GraphOp.Node, symbol, relation: null, cancellationToken).ConfigureAwait(false)
                ?? await UnresolvedAsync(input, view, GraphOp.Node, symbol, cancellationToken).ConfigureAwait(false);
        }

        var path = Str(input, "path");

        return await PagedAsync(input, view, GraphOp.Node, new JsonObject { ["symbol"] = card.Id, ["path"] = path }, $"node {ReportText.Printable(symbol)}", async (on, token) =>
        {
            var leading = new List<string> { GraphLines.Of(card) };

            if (Narrow(on, path) is not { } kept)
            {
                return new GraphAnswer([.. leading, NoFileAt(path!)], [], [], [card.Id], []);
            }

            var sections = new List<GraphSection>();
            var notes = new List<string>();
            var left = new HashSet<string>(StringComparer.Ordinal);

            // Each file's definition of it, where several files each define it: two programs' functions of one name, one node here.
            var definitions = on.DefinitionsOf(card.Id).Where(part => kept.Holds(part.Path)).ToList();

            if (definitions.Where(part => MayRead(part.Path)).ToList() is { Count: > 0 } defined)
            {
                sections.Add(Section($"defined in {ReportText.Counted(definitions.Select(part => part.Path).Distinct(StringComparer.Ordinal).Count(), "file")}, each a definition of its own - code of a file that defines it is bound to that one, any other code to that of the program it is built into:", [.. defined.Select(one => new GraphEntry($"  {ReportText.Printable(one.Path)}:{one.Node.Start.ToString(CultureInfo.InvariantCulture)}-{one.Node.End.ToString(CultureInfo.InvariantCulture)}"))], NodeLinesAKind));
            }

            // What names it, each at its line, but where a type built on it is declared: its own card beneath says that line. Then what it names
            // and is built on, each a card.
            var edges = on.Edges(card.Id);
            var built = edges.Derived.Concat(edges.Implementations).Select(edge => (edge.Card.Id, edge.Card.Path, edge.Card.Start)).ToHashSet();
            var references = on.ReferencesTo(card.Id, GraphRelations.Naming);
            var naming = references.Where(reference => !built.Contains((reference.Holder.Id, reference.Path, reference.Line)));

            if (ReferencesSaid(on, string.Empty, naming, kept, one => left.Add(one.Id)) is { } named)
            {
                sections.Add(named);
            }

            foreach (var (group, members) in edges.Groups)
            {
                var held = members.Select(edge => PartIn(on, edge.Card, kept) is { } part ? edge with { Card = part } : null).OfType<GraphEdge>().ToList();
                var shown = held.Where(edge => Reads(edge.Card)).ToList();
                left.UnionWith(held.Except(shown).Select(edge => edge.Card.Id));

                if (shown.Count > 0)
                {
                    sections.Add(Section($"{group} ({shown.Count}):", [.. shown.Select(edge => new GraphEntry("  " + EdgeLine(edge)))], NodeLinesAKind));
                }
            }

            if (references.Count == 0)
            {
                notes.AddRange(MadeAlone(on, card, GraphRelations.Naming));
            }

            notes.AddRange(Notes(left.Count));
            notes.AddRange(on.UnreadOf(card));

            if (sections.Count == 0 && on.Unsure(card.Id))
            {
                var searched = await SearchAsync(card.Name, token, kept).ConfigureAwait(false);
                sections.AddRange(searched.SectionsOf(card.Name));
                notes.AddRange(searched.NoHitsOf(card.Name));
                notes.AddRange(searched.Notes);
            }

            return new GraphAnswer(leading, sections, notes, [card.Id], []).Partly(NotBoundOf(on, card, kept.Holds, isNone: references.Count == 0), 1);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What an answer of what names <paramref name="card"/>, or what it names, may miss: of the files <paramref name="holds"/> says it may give a place of; <paramref name="isNone"/> where it gives none.</summary>
    /// <param name="on">The view.</param>
    /// <param name="card">The node asked of.</param>
    /// <param name="holds">Whether a file is one the answer may give a place of; every file where it is null.</param>
    /// <param name="isNone">Whether the answer gives none.</param>
    /// <param name="walked">Every node the answer went on from, where it is a walk: what names one of them adds to it as what names the node does.</param>
    /// <param name="named">Whether the answer is of what names the node, and not of what it names.</param>
    private IReadOnlyList<string> NotBoundOf(CodebaseGraphQueries on, GraphCard card, Func<string, bool>? holds, bool isNone, IEnumerable<GraphCard>? walked = null, bool named = true)
        => on.NotBound.Of(new(on.NotBound.LanguageOf(card.Id, card.Kind, card.SubKind, card.Path)) { Reached = named ? [card.Id, .. (walked ?? []).Select(one => one.Id)] : [], Walked = [.. (walked ?? []).Select(one => (one.Name, on.NotBound.LanguageOf(one.Id, one.Kind, one.SubKind, one.Path)))], Names = [card.Name], Holds = holds, MayRead = MayRead, IsNone = isNone });

    private async Task<GraphToolAnswer> RelatedAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbol = Str(input, "symbol")!;
        var relation = Str(input, "relation")!;
        var depth = Int(input, "depth") ?? 1;
        var view = Queries;

        if (Resolved(view, symbol) is not { } card)
        {
            return await OutsideAsync(input, view, GraphOp.Related, symbol, relation, cancellationToken).ConfigureAwait(false)
                ?? await UnresolvedAsync(input, view, GraphOp.Related, symbol, cancellationToken).ConfigureAwait(false);
        }

        var path = Str(input, "path");

        return await PagedAsync(input, view, GraphOp.Related, new JsonObject { ["symbol"] = card.Id, ["relation"] = relation, ["depth"] = depth, ["path"] = path }, $"related {ReportText.Printable(symbol)}", async (on, token) =>
        {
            if (Narrow(on, path) is not { } within)
            {
                return new GraphAnswer([NoFileAt(path!)], [], [], [card.Id], []);
            }

            var sections = new List<GraphSection>();
            var notes = new List<string>();
            var none = $"no node is {relation} of '{ReportText.Printable(card.Qualified)}'{within.Said}";

            // One hop off, what the node itself names is told by its own files, and what names it by those the answer is narrowed to; further, by any.
            var own = on.PartsOf(card.Id).Select(part => part.Path).Append(card.Path).ToHashSet(StringComparer.Ordinal);
            var reached = depth == 1 && GraphRelations.Names(relation) ? [] : on.Related(card.Id, relation, depth);
            var walked = reached.Where(one => one.Distance < depth).Select(one => one.Card).ToList();
            own.UnionWith(walked.SelectMany(one => on.PartsOf(one.Id).Select(part => part.Path).Append(one.Path)));
            var outward = GraphRelations.Edges(relation).All(edge => edge.Side == GraphSide.Out);
            IReadOnlyList<string> Partly(bool isNone) => NotBoundOf(on, card, outward ? own.Contains : depth > 1 ? null : within.Holds, isNone, walked, named: !outward);

            // What names it, one hop off, is shown at the lines that do; what a relation reaches otherwise, or further, by its cards.
            if (depth == 1 && GraphRelations.Names(relation))
            {
                var left = new HashSet<string>(StringComparer.Ordinal);
                var named = ReferencesSaid(on, $"{relation} of '{ReportText.Printable(card.Qualified)}': ", on.ReferencesTo(card.Id, GraphRelations.Edges(relation), GraphRelations.Into(relation), GraphRelations.ReachesThroughHeld(relation)), within, one => left.Add(one.Id));
                notes.AddRange(Notes(left.Count));

                if (named is not null)
                {
                    return new GraphAnswer([], [named], notes, [card.Id], []).Partly(Partly(isNone: false), 0);
                }

                if (left.Count == 0 && path is null)
                {
                    notes.AddRange(MadeAlone(on, card, GraphRelations.Edges(relation)));
                }
            }

            var held = reached.Select(one => PartIn(on, one.Card, within) is { } part ? one with { Card = part } : null).OfType<GraphReached>().ToList();
            var kept = held.Where(one => Reads(one.Card)).ToList();
            var lines = kept.GroupBy(one => one.Distance).OrderBy(hop => hop.Key).Select(hop => Section(depth == 1 ? null : $"{Number(hop.Key)} away:", GraphLines.ByFile(hop.Select(one => Place(on, one.Card, string.Join(' ', new[]
            {
                one.Through is { } through ? $"through {on.NameInType(through)}" : string.Empty,
                one.Candidates ? $"({CodeConfidences.Candidates})" : string.Empty,
            }.Where(word => word.Length > 0))))), int.MaxValue)).ToList();
            var leading = new[] { lines.Count == 0 ? none : $"{relation} of '{ReportText.Printable(card.Qualified)}': {ReportText.Counted(kept.Count, "node")}{within.Said}" };
            notes.AddRange(Notes(held.Count - kept.Count));

            if (lines.Count == 0 && on.Unsure(card.Id))
            {
                var searched = await SearchAsync(card.Name, token, within).ConfigureAwait(false);
                sections.AddRange(searched.SectionsOf(card.Name));
                notes.AddRange(searched.NoHitsOf(card.Name));
                notes.AddRange(searched.Notes);
            }

            return new GraphAnswer(leading, lines.Count == 0 ? sections : lines, notes, [card.Id], []).Partly(Partly(lines.Count == 0), 0);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GraphToolAnswer> OutlineAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var view = Queries;

        if (Str(input, "path") is { } given)
        {
            var path = Held(view, given) ?? given;
            var printed = ReportText.Printable(path);

            // A path the view holds no file at is a directory where it holds files under it: each of them outlined.
            if (view.OutlineFile(path) is null && view.FilesUnder(given, _case ??= _places.Paths.ComparisonIn(view.Tree)) is not null)
            {
                var directory = CodebaseGraphQueries.DirectoryNamed(given);

                return await PagedAsync(input, view, GraphOp.Outline, new JsonObject { ["path"] = directory }, $"outline {DirectoryShown(directory)}", (on, token) => Task.FromResult(DirectoryOf(on, directory)), cancellationToken).ConfigureAwait(false);
            }

            if (!MayRead(path))
            {
                return Said(input, $"outline {printed}", $"'{printed}' is a file your reads do not reach");
            }

            if (view.OutlineFile(path) is not { } cards)
            {
                return Said(input, $"outline {printed}", $"the view holds no file or directory at '{printed}'");
            }

            return await PagedAsync(input, view, GraphOp.Outline, new JsonObject { ["path"] = path }, $"outline {printed}", (on, token) => Task.FromResult(OutlineOf(on, path, cards)), cancellationToken).ConfigureAwait(false);
        }

        if (Str(input, "symbol") is { } symbol)
        {
            if (Resolved(view, symbol) is not { } card)
            {
                return await UnresolvedAsync(input, view, GraphOp.Outline, symbol, cancellationToken).ConfigureAwait(false);
            }

            return await PagedAsync(input, view, GraphOp.Outline, new JsonObject { ["symbol"] = card.Id }, $"outline {ReportText.Printable(symbol)}", (on, token) =>
            {
                var (kept, left) = Readable(on.OutlineType(card.Id));

                return Task.FromResult(new GraphAnswer(
                    MembersOf(card, kept),
                    kept.Count == 0 ? [] : [Section(null, [.. Outlined(kept, card.Path)], OutlineLines)],
                    Notes(left),
                    [],
                    []));
            }, cancellationToken).ConfigureAwait(false);
        }

        // The repository's overview is the answer's whole result: made once, by the page that computes it.
        return await PagedAsync(input, view, GraphOp.Outline, new JsonObject(), "outline", (on, token) =>
        {
            var overview = on.Overview();
            var lines = new List<string>();
            lines.AddRange(overview.Projects.Where(Reads).Select(project => "project " + GraphLines.Of(project)));
            lines.AddRange(overview.Directories
                .Select(directory => (directory.Directory, Files: directory.Files.Count(MayRead)))
                .Where(directory => directory.Files > 0)
                .Select(directory => $"directory {ReportText.Printable(directory.Directory)} ({ReportText.Counted(directory.Files, "file")})"));
            lines.AddRange(overview.Namespaces
                .Where(one => one.Files.Any(MayRead))
                .Select(one => $"namespace {ReportText.Printable(one.Card.Qualified)} ({ReportText.Counted(one.Declarations.Count(Reads), "declaration")})"));

            // The root's own files, outlined as a directory's are: what no top directory's count says.
            var (files, left) = FilesOf([.. overview.Directories.Where(directory => directory.Directory == ".").SelectMany(directory => directory.Files)]);
            List<GraphSection> sections = lines.Count == 0 ? [] : [Section(null, [.. lines.Select(line => new GraphEntry(line))], OutlineLines)];

            if (files.Count > 0)
            {
                sections.Add(Section($"{DirectoryShown(string.Empty)} ({ReportText.Counted(files.Count, "file")}):", [.. files.SelectMany(file => FileEntries(on, file))], OutlineLines));
            }

            return Task.FromResult(new GraphAnswer(RepositoryOf(on, lines), sections, FilesLeft(left), [], []));
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A directory outline's answer: every file the view holds under <paramref name="directory"/> - its subdirectories'
    /// among them - that the step may read, those it may not counted; a section for each directory that holds any of them
    /// directly, by path, each file one result whose block holds its top declarations (<see cref="FileEntries"/>).
    /// </summary>
    private GraphAnswer DirectoryOf(CodebaseGraphQueries view, string directory)
    {
        var (files, left) = FilesOf(view.FilesUnder(directory, _case ??= _places.Paths.ComparisonIn(view.Tree)) ?? []);
        var shown = DirectoryShown(directory);
        var leading = new List<string> { $"outline of {shown} ({ReportText.Counted(files.Count, "file")}):" };

        if (files.Count == 0)
        {
            leading.Add($"no file under {shown} is one your reads reach");
        }

        IReadOnlyList<GraphSection> sections = [.. files
            .GroupBy(CodeGraphIds.DirectoryOf, StringComparer.Ordinal)
            .OrderBy(held => held.Key, StringComparer.Ordinal)
            .Select(held => Section($"{DirectoryShown(held.Key)} ({ReportText.Counted(held.Count(), "file")}):", [.. held.SelectMany(file => FileEntries(view, file))], OutlineLines))];

        return new GraphAnswer(leading, sections, FilesLeft(left), [], []);
    }

    /// <summary>Of <paramref name="files"/>, by path, those the step may read, and how many it may not.</summary>
    private (List<string> Files, int Left) FilesOf(IReadOnlyList<string> files)
    {
        var kept = files.Where(MayRead).Order(StringComparer.Ordinal).ToList();
        return (kept, files.Count - kept.Count);
    }

    /// <summary>The note of the files an outline left out because the step's reads do not reach them.</summary>
    private static IReadOnlyList<string> FilesLeft(int left) => left == 0 ? [] : [$"{ReportText.Counted(left, "file")} left out: your reads do not reach them"];

    /// <summary>A directory as an outline names it, with its trailing separator: <c>./</c> for the tree's root.</summary>
    private static string DirectoryShown(string directory) => directory.Length == 0 ? "./" : $"{ReportText.Printable(directory)}/";

    /// <summary>
    /// One file of a directory outline, as one result's block: its own node's line - or its path where the view holds no
    /// node of it - with the language that read it, or the state no language read it in, and <c>test</c> where it is test
    /// code; then, riding on it, each of its top declarations (<see cref="CodebaseGraphQueries.TopDeclarations"/>), each
    /// with what it tests where the graph's <c>tests</c> edges say so, the targets the step may not read left out.
    /// </summary>
    private IEnumerable<GraphEntry> FileEntries(CodebaseGraphQueries view, string path)
    {
        var block = ReportText.Printable(path);
        var node = CodeGraphIds.FileId(path);
        var entry = view.FileAt(path)!;
        var head = view.Part(node, path) is { } file ? $"{block}:{GraphLines.Lines(file.Start, file.End)}" : block;
        var read = view.ReadByALanguage(path) && entry.Language is { } language ? language : entry.State;

        yield return new GraphEntry($"{head} | {read}{(view.TestFile(path) ? " | test" : string.Empty)}", GoesOn: block, Node: node);

        foreach (var top in view.TopDeclarations(path))
        {
            var tests = top.Tests.Where(Reads).Select(target => ReportText.Printable(view.NameInType(target))).ToList();
            var tested = tests.Count == 0 ? string.Empty : $" | tests {string.Join(", ", tests)}";

            yield return new GraphEntry($"  {ReportText.Printable(top.Card.Name)} {GraphLines.Lines(top.Card.Start, top.Card.End)}{tested}", Lines: 0, GoesOn: block, Node: node);
        }
    }

    /// <summary>
    /// A file outline's answer: its leading line, then what the graph does not hold of the file - every place its reader
    /// stopped or could not bind, however many, paged as any entry is - then its declarations as one section.
    /// </summary>
    private static GraphAnswer OutlineOf(CodebaseGraphQueries view, string path, IReadOnlyList<GraphCard> cards)
    {
        var leading = new List<string> { $"outline of {ReportText.Printable(path)} ({ReportText.Counted(cards.Count, "declaration")}):" };

        // What the graph does not hold of the file is said before what it does: an outline that stops where its reader did is never read as the whole file.
        List<GraphEntry> unread = [.. view.Unread(path).Select(line => new GraphEntry(line, Lines: 0))];

        if (cards.Count == 0)
        {
            unread.Add(new GraphEntry("no declaration", Lines: 0));
        }

        return new(
            leading,
            [.. unread.Count == 0 ? [] : new[] { Section(null, unread, OutlineLines) }, .. cards.Count == 0 ? [] : new[] { Section(null, [.. Outlined(cards, path)], OutlineLines) }],
            [],
            [],
            []);
    }

    /// <summary>
    /// The declarations of an outline, each by its name and its lines, one in another beneath it: no signature, no summary - <c>body</c> gives what is chosen. One with no name of its own, a lambda, is
    /// none to ask by, and is left out. Those of another file than <paramref name="path"/>, which the answer's head names, stand beneath their own file's path.
    /// </summary>
    private static IEnumerable<GraphEntry> Outlined(IReadOnlyList<GraphCard> cards, string path)
    {
        var around = new Stack<GraphCard>();
        var within = cards.All(card => card.Path == path) ? path : null;

        foreach (var card in cards.Where(card => !card.Name.StartsWith('<')))
        {
            while (around.TryPeek(out var above) && !(above.Start <= card.Start && card.End <= above.End && above.Path == card.Path))
            {
                around.Pop();
            }

            if (card.Path != within)
            {
                within = card.Path;
                yield return new(ReportText.Printable(within), Lines: 0, GoesOn: ReportText.Printable(within), Node: CodeGraphIds.FileId(within)) { NamesFile = true };
            }

            var block = within == path ? null : ReportText.Printable(within);
            yield return new($"{new string(' ', around.Count + 1)}{ReportText.Printable(card.Name)} {GraphLines.Lines(card.Start, card.End)}", GoesOn: block, Node: block is null ? null : CodeGraphIds.FileId(within));
            around.Push(card);
        }
    }

    /// <summary>A type outline's leading lines: its card, and where it holds none, that said.</summary>
    private IReadOnlyList<string> MembersOf(GraphCard card, IReadOnlyList<GraphCard> members)
    {
        var leading = new List<string> { $"{ReportText.Printable(card.Qualified)} {ReportText.Printable(card.Path)}:{GraphLines.Lines(card.Start, card.End)}" };

        if (members.Count == 0)
        {
            leading.Add("no declaration inside it");
        }

        return leading;
    }

    /// <summary>The repository outline's leading lines: the view, its commit and its files, and where it holds none, that said.</summary>
    private static IReadOnlyList<string> RepositoryOf(CodebaseGraphQueries view, IReadOnlyList<string> lines)
    {
        var leading = new List<string> { $"{view.View} at {view.Head ?? "no commit"}: {ReportText.Counted(view.FileCount, "file")}" };

        if (lines.Count == 0)
        {
            leading.Add("nothing to outline");
        }

        return leading;
    }

    /// <summary>
    /// <c>around</c>: a node's place, in one answer - its card; what it is declared in, outermost first - its file, its
    /// namespace, its type (<see cref="CodebaseGraphQueries.Containers"/>); its siblings in the nearest of those
    /// (<see cref="CodebaseGraphQueries.Siblings"/>); what is declared inside it (<see cref="CodebaseGraphQueries.Inside"/>);
    /// the declarations just before and after it in its file (<see cref="CodebaseGraphQueries.Beside"/>); and its callers and
    /// callees, as <c>node</c> gives them - each a node line with its span and hash, a section of its own counted in its
    /// caption, at <see cref="NodeLinesAKind"/> a page, the nodes the step may not read left out and counted, and a text
    /// search where it is given none and the graph is not sure, as <c>node</c> adds one.
    /// </summary>
    private async Task<GraphToolAnswer> AroundAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbol = Str(input, "symbol")!;
        var view = Queries;

        if (Resolved(view, symbol) is not { } card)
        {
            return await UnresolvedAsync(input, view, GraphOp.Around, symbol, cancellationToken).ConfigureAwait(false);
        }

        return await PagedAsync(input, view, GraphOp.Around, new JsonObject { ["symbol"] = card.Id }, $"around {ReportText.Printable(symbol)}", async (on, token) =>
        {
            var sections = new List<GraphSection>();
            var left = 0;

            void Add(string caption, IReadOnlyList<GraphCard> cards, bool counted = true)
            {
                var (kept, unread) = Readable(cards);
                left += unread;

                if (kept.Count > 0)
                {
                    sections.Add(Section(counted ? $"{caption} ({kept.Count}):" : $"{caption}:", [.. kept.Select(one => new GraphEntry("  " + GraphLines.Of(one)))], NodeLinesAKind));
                }
            }

            Add("declared in", on.Containers(card.Id, card.Path), counted: false);
            Add("siblings", on.Siblings(card.Id, card.Path));
            Add("members", on.Inside(card.Id, card.Path));

            var (before, after) = on.Beside(card.Id, card.Path);
            List<GraphEntry> beside = [.. new (string Side, GraphCard? Card)[] { ("before", before), ("after", after) }
                .Where(side => side.Card is not null && Reads(side.Card))
                .Select(side => new GraphEntry($"  {side.Side}: {GraphLines.Of(side.Card!)}"))];

            if (beside.Count > 0)
            {
                sections.Add(Section("beside it:", beside, NodeLinesAKind));
            }

            // Its callers and callees as node gives them, each edge with how sure it is.
            var edges = on.Edges(card.Id);
            var bound = false;

            foreach (var (group, members) in new[] { ("callers", edges.Callers), ("callees", edges.Callees) })
            {
                var kept = members.Where(edge => Reads(edge.Card)).ToList();
                left += members.Count - kept.Count;

                if (kept.Count > 0)
                {
                    bound = true;
                    sections.Add(Section($"{group} ({kept.Count}):", [.. kept.Select(edge => new GraphEntry("  " + EdgeLine(edge)))], NodeLinesAKind));
                }
            }

            var notes = new List<string>(Notes(left));

            if (!bound && on.Unsure(card.Id))
            {
                var searched = await SearchAsync(card.Name, token).ConfigureAwait(false);
                sections.AddRange(searched.SectionsOf(card.Name));
                notes.AddRange(searched.NoHitsOf(card.Name));
                notes.AddRange(searched.Notes);
            }

            return new GraphAnswer([GraphLines.Of(card)], sections, notes, [card.Id], []).Partly(NotBoundOf(on, card, holds: null, isNone: edges.Callers.Count == 0), 1);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>impact</c>: what a change of a node reaches - the one walk of a change's impact the change-first pack leads with
    /// (<see cref="CodebaseContextPack.Impact"/>), from the node, every other part of its declaration and each member a type declares - every other node it
    /// settles under a section of the relation whose edge reached it, the first of <see cref="GraphRelations.Impact"/> in
    /// their order and its tests last: what calls or makes it at every distance, what reads, writes or names it, what it overrides and what overrides it, its
    /// implementations, the interface members that dispatch to it, its derived types, what reads the file it is and what
    /// imports it or takes it in, and every test that reaches any of them. Each a node line with how many edges its best
    /// path has and that path, each edge of it said as the pack says one and its confidence where it is not exact, nearest
    /// first and then best first, at <see cref="RelatedLines"/> of each a page; a node the step may not read is neither
    /// listed nor gone through, only counted, and a text search is added where it reaches nothing and the graph is not sure, as <c>related</c>
    /// adds one.
    /// </summary>
    private async Task<GraphToolAnswer> ImpactAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbol = Str(input, "symbol")!;
        var view = Queries;

        if (Resolved(view, symbol) is not { } card)
        {
            return await UnresolvedAsync(input, view, GraphOp.Impact, symbol, cancellationToken).ConfigureAwait(false);
        }

        var path = Str(input, "path");

        return await PagedAsync(input, view, GraphOp.Impact, new JsonObject { ["symbol"] = card.Id, ["path"] = path }, $"impact {ReportText.Printable(symbol)}", async (on, token) =>
        {
            if (Narrow(on, path) is not { } within)
            {
                return new GraphAnswer([NoFileAt(path!)], [], [], [card.Id], []);
            }

            var left = new HashSet<string>(StringComparer.Ordinal);

            var walked = new Dictionary<string, GraphCard>(StringComparer.Ordinal);

            bool Through(GraphCard reached)
            {
                if (Reads(reached))
                {
                    walked.TryAdd(reached.Id, reached);
                    return true;
                }

                left.Add(reached.Id);
                return false;
            }

            // A type is changed with what it declares: each of its members is where the walk begins, and none is what it reaches.
            var own = on.OneDeclaration(card.Id);
            var sources = own.Concat(own.SelectMany(on.HeldBy)).Distinct(StringComparer.Ordinal).Where(part => Through(on.Card(part))).Select(part => new GraphWalked(part, CodebaseContextPack.EditedWeight, 0, 0));
            var settled = new Dictionary<string, GraphWalked>(StringComparer.Ordinal);
            var reached = new List<GraphWalked>();

            foreach (var one in CodebaseContextPack.Impact(on, sources, id => Through(on.Card(id))))
            {
                settled[one.Id] = one;

                // The walk goes through every file; what is narrowed is what the answer gives of it.
                if (one.By is { } by && on.IsTold(by with { To = one.Id }) && PartIn(on, on.Card(one.Id), within) is not null)
                {
                    reached.Add(one);
                }
            }

            // The path each node's best walk reached it by, from it back to the node asked about - every node on it settled
            // before it, and named by its handle too, for an override and what it overrides carry one name; a set of files
            // by what it holds, for no answer names one otherwise.
            string PathOf(GraphWalked one)
            {
                var steps = new List<string>();

                for (var at = one; at.By is { } by; at = settled[at.From!])
                {
                    var from = on.Card(at.From!);
                    var named = on.IsSet(from.Id) ? ReportText.Printable(from.Name) : $"{ReportText.Printable(from.Name)} ({from.Handle})";
                    var phrase = steps.Count == 0 ? CodebaseContextPack.Phrase(by, named) : CodebaseContextPack.Which(by, named);
                    steps.Add(string.Equals(by.Confidence, CodeConfidences.Exact, StringComparison.Ordinal) ? phrase : $"{phrase} ({by.Confidence})");
                }

                return string.Join(", ", steps);
            }

            // Each under one relation: a test under the tests, however it came to be reached, any other under the first that follows its edge.
            var sections = new List<GraphSection>();
            var under = reached.ToLookup(one => on.IsTest(one.Id) ? GraphRelations.Tests : GraphRelations.Impact.First(relation => GraphRelations.Edges(relation).Contains((one.By!.Side, one.By.Kind))), StringComparer.Ordinal);

            foreach (var relation in GraphRelations.Impact.Where(relation => relation != GraphRelations.Tests).Append(GraphRelations.Tests))
            {
                var of = under[relation].OrderBy(one => one.Hop).ToList();

                if (of.Count > 0)
                {
                    sections.Add(Section($"{relation} ({of.Count}):", [.. of.Select(one => new GraphEntry($"  {one.Hop.ToString(CultureInfo.InvariantCulture)}: {GraphLines.Of(PartIn(on, on.Card(one.Id), within)!)} | {PathOf(one)}"))], RelatedLines));
                }
            }

            var leading = new List<string> { GraphLines.Of(card) };

            if (reached.Count == 0)
            {
                leading.Add($"a change of '{ReportText.Printable(card.Qualified)}' reaches no other node the graph holds{within.Said}");
            }

            var notes = new List<string>(Notes(left.Count));

            if (reached.Count == 0 && on.Unsure(card.Id))
            {
                var searched = await SearchAsync(card.Name, token, within).ConfigureAwait(false);
                sections.AddRange(searched.SectionsOf(card.Name));
                notes.AddRange(searched.NoHitsOf(card.Name));
                notes.AddRange(searched.Notes);
            }

            return new GraphAnswer(leading, sections, notes, [card.Id], []).Partly(NotBoundOf(on, card, holds: null, isNone: reached.Count == 0, walked.Values), 1);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GraphToolAnswer> BodyAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var full = Flag(input, "full");
        var view = Queries;
        var symbols = SymbolsOf(view, input);
        var ask = new JsonObject
        {
            ["symbols"] = new JsonArray([.. symbols.Select(symbol => (JsonNode)(Resolved(view, symbol)?.Id ?? symbol))]),
            ["full"] = full,
        };

        return await PagedAsync(input, view, GraphOp.Body, ask, $"body {string.Join(", ", symbols.Select(ReportText.Printable))}", async (on, token) =>
        {
            var entries = new List<GraphEntry>();
            var asked = new List<string>();
            var read = new List<GraphFileRead>();
            var searched = new Searches(this);

            // What the answer visited is known to it, and never visited again: a symbol named twice is said once, a node
            // two symbols resolve to served once, and a file two nodes are declared in read once - again only where an
            // extract of it found its lines moved, which makes it a file the answer has not read.
            var named = new HashSet<string>(StringComparer.Ordinal);
            var served = new HashSet<string>(StringComparer.Ordinal);
            var files = new Dictionary<string, (IReadOnlyList<string>? Lines, string? Digest, string? Why)>(StringComparer.Ordinal);

            var charsets = CharsetsNow();

            async Task<(IReadOnlyList<string>? Lines, string? Digest, string? Why)> LinesOfAsync(string path, CancellationToken token)
            {
                if (!files.TryGetValue(path, out var lines))
                {
                    files[path] = lines = await ReadLinesAsync(path, token, charsets).ConfigureAwait(false);
                }

                return lines;
            }

            // Each symbol named once, resolved on the view the answer begins on.
            var cards = new List<(string Symbol, GraphCard? Card, bool Gone)>();

            foreach (var symbol in symbols)
            {
                if (named.Add(symbol))
                {
                    cards.Add((symbol, Resolved(on, symbol), Gone: false));
                }
            }

            // The files of the declarations whose lines moved since the view was read are checked again before any is
            // served, where the tool may check them - every one of them in one check, so the answer pays for those files and
            // one view - and each declaration of theirs is served as it is now, from the view that check left, which the
            // answer goes on from and ends on; one it no longer declares in its file is said so.
            if (checkAgain is not null)
            {
                var moved = new List<string>();
                var movedSet = new HashSet<string>(StringComparer.Ordinal);

                foreach (var (_, card, _) in cards)
                {
                    if (card is { Hash: { } was } && !movedSet.Contains(card.Path)
                        && (await LinesOfAsync(card.Path, token).ConfigureAwait(false)).Lines is { } now && Hash(now, card) != was)
                    {
                        movedSet.Add(card.Path);
                        moved.Add(card.Path);
                    }
                }

                if (moved.Count > 0)
                {
                    on = await ExtractedAgainAsync(moved, token).ConfigureAwait(false);

                    foreach (var path in moved)
                    {
                        files.Remove(path);
                    }

                    cards = [.. cards.Select(one => one.Card is { } card && movedSet.Contains(card.Path)
                        ? on.Part(card.Id, card.Path) is { } found ? (one.Symbol, found, false) : (one.Symbol, card, true)
                        : one)];
                }
            }

            foreach (var (symbol, resolved, gone) in cards)
            {
                if (resolved is not { } card)
                {
                    // A symbol that names no one node is said inside the answer, as its own lines are: a body is one
                    // stream. The lines a text search adds for it are the fallback's own section, at its own size a page.
                    var (said, word, scope) = Unresolved(on, symbol);
                    entries.AddRange(said);

                    if (word is not null)
                    {
                        await searched.AddAsync(word, scope, token).ConfigureAwait(false);
                    }

                    continue;
                }

                if (!served.Add(card.Id))
                {
                    continue;
                }

                asked.Add(card.Id);

                if (gone)
                {
                    entries.Add(new($"'{ReportText.Printable(card.Qualified)}' is no longer declared in '{ReportText.Printable(card.Path)}'", Lines: 0));
                    continue;
                }

                var (lines, digest, why) = await LinesOfAsync(card.Path, token).ConfigureAwait(false);
                var hash = lines is null || card.Hash is null ? null : Hash(lines, card);

                if (lines is null)
                {
                    entries.Add(new($"'{ReportText.Printable(card.Qualified)}' is not read: {why}", Lines: 0));
                    continue;
                }

                // A span the file no longer reaches has no lines to number: said, never served from where they are not.
                if (hash == Gone)
                {
                    entries.Add(new($"'{ReportText.Printable(card.Qualified)}' is not at {ReportText.Printable(card.Path)}:{card.Start}-{card.End} now: the file holds {ReportText.Counted(lines.Count, "line")}; find it again", Lines: 0));
                    continue;
                }

                var qualified = ReportText.Printable(card.Qualified);
                var head = $"{card.Handle} {qualified} {ReportText.Printable(card.Path)}:{card.Start}-{card.End}";

                // A whole file is no declaration and has no hash; a declaration's is the one its lines give now.
                if (hash is not null)
                {
                    head += $" #{hash}";

                    if (!Same(hash, card.Hash))
                    {
                        head += $" (changed since the graph read it as #{card.Hash})";
                    }
                }

                // The block's head and every line of it name the node, so a page that ends inside it says it goes on; each
                // served line names its file, which the page that gives it leaves viewed as its lines were read.
                entries.Add(new(head, Lines: 0, GoesOn: qualified, Node: card.Id));

                foreach (var (text, number) in Shown(on, card, CodebaseGraphQueries.Body(card, lines), full))
                {
                    entries.Add(number is { } line
                        ? new($"{line.ToString(CultureInfo.InvariantCulture)}\t{text}", Lines: 1, GoesOn: qualified, Node: card.Id, File: card.Path)
                        : new(text, Lines: 0, GoesOn: qualified, Node: card.Id));
                }

                // A file read again in one answer - its extract found its lines moved - is viewed as the first read found it:
                // where the later read differs, an edit made from the earlier lines is refused as changed since viewed.
                if (!read.Any(file => string.Equals(file.Path, card.Path, StringComparison.Ordinal)))
                {
                    read.Add(new GraphFileRead(card.Path, digest!));
                }
            }

            return new GraphAnswer([], [Section(null, entries, BodyLines), .. searched.Sections], searched.Notes, asked.Distinct(StringComparer.Ordinal).ToList(), read) { On = on };
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>sites</c>: every place that decides the data named - what defines it, holds it as a key, calls it, uses it, makes
    /// it, names it by its kind, inherits it, implements or overrides it (<see cref="CodebaseGraphQueries.SitesOf"/>, every
    /// definer's own edges and each member it answers, one hop each - the callers its card counts through an interface member
    /// among them - so a hub is listed and never walked through), every literal that holds it,
    /// and every line that holds it of the files the graph does not answer of it
    /// (<see cref="CodebaseGraphQueries.TextScopeOf"/>) - each place one card, the node at it, saying every way it decides,
    /// the places by file (<see cref="GraphLines.ByFile"/>), and a raw line where the graph read no node of its file. A
    /// data that names a node by itself - its handle, its id, a <c>path:line</c> - asks of that node, its name, as a source
    /// writes it and read off its qualified name however the data asks (<see cref="GraphSitesSearch.Named"/>), the word its
    /// literals and the text are searched for, and a selector is searched for as it is written; a name written with its
    /// scopes, or a key path in any spelling its reader reads - but for a name a definer, none of them a key, is found by as it
    /// is written, by its name, its qualified name or with some of its scopes, which is searched for as that name - is searched
    /// for by its last name, as code and data write it - one written after another that nothing declares by the lines that hold both, those that hold its last name alone counted -, and each key path it names by its places as an environment variable
    /// writes them too (<see cref="CodebaseGraphQueries.SitesSearch"/>, <see cref="GraphSitesSearch"/>: no pattern, whatever the
    /// word's length and however many key paths it names); a quoted one asks by its value alone, never the symbols. Every place
    /// passes the step's reads at one gate (<see cref="SiteList"/>), and those they do not reach are counted. The coverage
    /// lines that end the answer say what the text search read, each file counted once it was read, and why; then one line names what
    /// the languages of the files it shows do not see (<see cref="Unseen"/>).
    /// </summary>
    private async Task<GraphToolAnswer> SitesAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var data = Str(input, "data")!;
        var view = Queries;

        return await PagedAsync(input, view, GraphOp.Sites, new JsonObject { ["data"] = data }, $"sites {ReportText.Printable(data.Trim())}", async (on, token) =>
        {
            var written = data.Trim();
            var quoted = CodebaseGraphQueries.QuotedValue(data);
            var sites = new SiteList(this, on);

            // The definers of the data - its declarations, and the keys it names, which are held and never defined. A quoted
            // data has none, for it asks by its value alone.
            var definers = quoted is null ? on.DefinersOf(written) : [];

            foreach (var card in definers)
            {
                sites.Add(card, string.Equals(card.SubKind, CodeSubKinds.Key, StringComparison.Ordinal) ? GraphSiteHows.HoldsTheKey : GraphSiteHows.Defines);
            }

            // What decides of the data beside its definers: one hop off every definer, a part walked as the node itself, each
            // node with how sure the surest edge that reaches it is - each place it reaches held to the step's reads where it
            // stands, so a readable caller of a definer the reads do not reach is listed, which tells nothing the step cannot
            // read itself.
            foreach (var group in on.SitesOf([.. definers.Select(card => card.Id)]))
            {
                foreach (var edge in group.Edges)
                {
                    sites.Add(edge.Card, group.How, edge.Confidence);
                }
            }

            // What the literals and the text are searched for (CodebaseGraphQueries.SitesSearch): the value; or the name of the
            // node the data names by itself, the selector it is written as, or its last name - a name written with its scopes,
            // a key path in any spelling, is written in code and in data by its last name (shape.Area(), "TimeoutSeconds": 30),
            // and a whole word of it is held by every longer name that ends with it - and each key path it names as an
            // environment variable writes it, which no whole word of its last key is held by: each line and value asked by the
            // search's characters alone, no pattern compiled however long the word or however many key paths it names.
            var searched = quoted is null ? on.SitesSearch(written, definers) : GraphSitesSearch.Literal(quoted);

            // A name nothing declares, written after another as code writes one: a place that holds its last name alone is most often another's, so those are counted. A key path's last key stands alone where data writes it.
            var scoped = quoted is null && definers.Count == 0 && !written.Replace("::", ".", StringComparison.Ordinal).Contains(':') && !written.Contains("__", StringComparison.Ordinal) ? Scoped(written) : null;
            var after = scoped is { } one ? GraphWord.Whole(one.Scope) : null;
            var rest = 0L;

            foreach (var place in on.LiteralSites(searched))
            {
                if (after?.In(place.Value) == false)
                {
                    rest++;
                    continue;
                }

                sites.AddLiteral(place);
            }

            // The text search: every file the graph does not answer of the data, each for the first reason it is so, counted
            // once the search read it; a name's references the linker bound to nothing of its name tell files of it. Each file
            // is told by the one path its listing names it by - what the search takes it by, each hit's and each read's - and
            // a file the graph answers of is never taken, so it is never counted among those the reader may not read.
            IReadOnlyList<string> names = quoted is null ? [.. definers.Select(card => card.Name).Append(searched.Word).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] : [];
            var unbound = on.UnboundNaming(names);
            var scopes = new Dictionary<string, GraphTextScope>(StringComparer.Ordinal);
            var read = new Dictionary<GraphTextScope, List<string>>();
            var hits = new Dictionary<GraphTextScope, int>();
            // Each file is searched as its language reads names (GraphSitesSearch.OfFile): compared as it compares them - a
            // file its name says no language of as the one its first line says runs it, the search decided by that line, the
            // first asked - and a constructor Dart calls by its type's name read so only where no node said whose it is and
            // Dart reads the file.
            var search = await TextSearchAsync(
                on,
                listed => ByFirstLine(searched, listed),
                listed =>
                {
                    if (on.TextScopeOf(listed, unbound, quoted is not null) is not { } scope)
                    {
                        return false;
                    }

                    scopes[listed] = scope;
                    return true;
                },
                hit =>
                {
                    if (after?.In(hit.Text) == false)
                    {
                        rest++;
                        return;
                    }

                    var scope = scopes[hit.Path];
                    hits[scope] = hits.GetValueOrDefault(scope) + 1;
                    sites.AddHit(hit, scope);
                },
                listed => (read.TryGetValue(scopes[listed], out var files) ? files : read[scopes[listed]] = []).Add(listed),
                token).ConfigureAwait(false);

            var notes = new List<string>(Coverage(read, hits, searched, names));
            notes.AddRange(Unseen(on, sites.Paths, isOfText: definers.Any(card => on.PartsOf(card.Id).Any(part => part.Node.Textual))));
            notes.AddRange(search.LeftOut(ReportText.Printable));

            if (rest > 0)
            {
                notes.Add(WithoutScope(rest, scoped!.Value.Name, scoped.Value.Scope));
            }

            // A place left out may be a node or a literal's line where the graph read no node: places, either way.
            if (sites.Left > 0)
            {
                notes.Add($"{ReportText.Counted(sites.Left, "place")} left out: in files your reads do not reach");
            }

            var leading = new List<string> { quoted is null ? $"every place that decides '{ReportText.Printable(written)}':" : $"every place that holds '{ReportText.Printable(quoted)}':" };
            var sections = sites.Sections();

            // Said of what was searched alone: the files the graph answers of were read from the graph, never by text.
            if (sections.Count == 0)
            {
                leading.Add(sites.Left > 0 ? "every place the graph holds of it is in a file your reads do not reach, and no line of the files searched by text holds it"
                    : quoted is null ? "the graph holds no declaration of it and no literal that holds it, and no line of the files searched by text holds it"
                    : "the graph holds no literal that holds it, and no line of the files searched by text holds it");
            }

            // What may name it: code of each definer's language; of any, where it has none or one is no code. A file that writes the name is searched by text,
            // which gives its lines, so what is left to say is what hides a use without the name; a value is asked of the text alone.
            var languages = definers.Select(card => on.NotBound.LanguageOf(card.Id, card.Kind, card.SubKind, card.Path)).DefaultIfEmpty(null).Distinct(StringComparer.Ordinal);
            var partly = languages.SelectMany(language => on.NotBound.Of(new(language) { MayRead = MayRead, Declarations = quoted is not null })).Distinct(StringComparer.Ordinal).ToList();

            // What the ask named, as the facts hold it: its definers the step may read.
            return new GraphAnswer(leading, sections, notes, [.. definers.Where(Reads).Select(card => card.Id)], []).Partly(partly, 1);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The coverage lines a <c>sites</c> answer ends with, of the files its text search read - each file once it was read,
    /// by why it was searched (<paramref name="read"/>), with the hits it gave: the files the graph lists only and the files it
    /// is unsure of; the files held in another state no implementation of a
    /// language read them in, by the state, those the graph does not hold, those whose extract it no longer holds, those it
    /// outlines, those holding a reference named the data it bound to nothing of that name, and those read for a value; the
    /// forms a selector was searched in, and how many key paths it names were searched as an environment variable writes
    /// each, where <paramref name="searched"/> searched any so.
    /// </summary>
    private static IEnumerable<string> Coverage(IReadOnlyDictionary<GraphTextScope, List<string>> read, IReadOnlyDictionary<GraphTextScope, int> hits, GraphSitesSearch searched, IReadOnlyList<string> names)
    {
        var word = searched.Word;

        string Searched(GraphTextScope scope, string said, bool too = false)
            => $"coverage: {ReportText.Counted(read[scope].Count, "file")} {said} searched by text{(too ? " too" : string.Empty)} - {ReportText.Counted(hits.GetValueOrDefault(scope), "hit")}";

        string Kinds(GraphTextScope scope) => KindsOf(read[scope]);

        var listed = new GraphTextScope(GraphTextReason.Unread, CodeFileStates.Listed);
        var unsure = new GraphTextScope(GraphTextReason.Unsure);
        var unheld = new GraphTextScope(GraphTextReason.Unheld);
        var unextracted = new GraphTextScope(GraphTextReason.Unextracted);
        var outlined = new GraphTextScope(GraphTextReason.Outlined);
        var unbound = new GraphTextScope(GraphTextReason.Unbound);
        var value = new GraphTextScope(GraphTextReason.Value);

        if (read.ContainsKey(listed))
        {
            yield return Searched(listed, $"the graph lists only ({Kinds(listed)})");
        }

        foreach (var state in CodeFileStates.All.Where(state => state != CodeFileStates.Listed && read.ContainsKey(new(GraphTextReason.Unread, state))))
        {
            var scope = new GraphTextScope(GraphTextReason.Unread, state);
            yield return Searched(scope, $"the graph holds {state}, read by no implementation of a language ({Kinds(scope)}),");
        }

        if (read.ContainsKey(unheld))
        {
            yield return Searched(unheld, $"the graph does not hold, written since its last sync or kept out of it ({Kinds(unheld)}),");
        }

        if (read.ContainsKey(unextracted))
        {
            yield return Searched(unextracted, $"whose extract the graph no longer holds, their declarations in no answer ({Kinds(unextracted)}),");
        }

        if (read.ContainsKey(unsure))
        {
            yield return Searched(unsure, "the graph is unsure of,", too: true);
        }

        if (read.ContainsKey(outlined))
        {
            yield return Searched(outlined, $"the graph outlines ({Kinds(outlined)}), their values and their text held by no literal of it,", too: true);
        }

        if (read.ContainsKey(unbound))
        {
            yield return Searched(unbound, $"holding a reference named {ReportText.Listed(names.Select(name => $"'{ReportText.Printable(name)}'"), "or")} that the graph bound to nothing of that name,", too: true);
        }

        if (read.ContainsKey(value))
        {
            yield return Searched(value, "the graph read, for it holds a value only where code writes it as a string literal,", too: true);
        }

        if (searched.Selector is { } bare)
        {
            yield return $"coverage: '{ReportText.Printable(word)}' searched as a rule writes it and as the name '{ReportText.Printable(bare)}', a whole word of a class list";
        }

        if (searched.Spellings.Count > 0)
        {
            yield return $"coverage: '{ReportText.Printable(word)}' searched as a whole word, and {ReportText.Counted(searched.Spellings.Count, "key path")} it names as an environment variable writes each, its places joined by '__'";
        }
    }

    /// <summary>
    /// The one line that names what the languages of an answer's files do not see: each language a file of <paramref name="shown"/> was read by
    /// (<see cref="CodebaseGraphQueries.ReadByALanguage"/>) that the step may read, in order, one rule for every language
    /// (<see cref="CodeGraphLimit"/>), with each limit whose sign (<see cref="CodeGraphLimit.Signs"/>) some of those files give - the kind of a
    /// dynamic mark one holds, or what the linker found of its references and its imports (<see cref="CodebaseGraphQueries.SignsOf"/>) - by its short
    /// name (<see cref="CodeGraphLimit.Name"/>) and how many files give it, then that none of its others is here, so no file asked about hides one; the help topic it points to
    /// (<see cref="HelpTopicNames.CodebaseGraphLanguages"/>) says each in full. The names alone: their words are the same in every answer, and an agent
    /// pays for them each time. None of a language the answer shows nothing of. What a <c>sites</c> answer ends with; a file no implementation of a
    /// language read is said by the coverage lines.
    /// </summary>
    /// <param name="view">The view the answer was made on.</param>
    /// <param name="shown">The files the answer shows a place in.</param>
    /// <param name="isOfText">Whether the data is a text that takes its name's place, a macro: that some use of one is not told (<see cref="CodeGraphResolverMarks.UsesUntold"/>) hides a place of no other.</param>
    private IReadOnlyList<string> Unseen(CodebaseGraphQueries view, IEnumerable<string> shown, bool isOfText)
    {
        var languages = shown
            .Where(path => MayRead(path) && view.ReadByALanguage(path))
            .GroupBy(path => view.FileAt(path)!.Language!, StringComparer.Ordinal)
            .OrderBy(language => language.Key, StringComparer.Ordinal);
        var said = new List<string>();

        foreach (var language in languages)
        {
            // A language no implementation of this build reads - an earlier build's - has no limit this build can say.
            if (CodeGraphExtractors.OfThisBuild.Find(language.Key) is not { } extractor)
            {
                continue;
            }

            var signs = language.Select(path => view.SignsOf(path).Where(sign => isOfText || sign != CodeGraphResolverMarks.UsesUntold).ToList()).ToList();
            List<string> named = [.. extractor.Help.DoesNotSee
                .Select(limit => (limit.Name, Showing: limit.Signs.Count == 0 ? 0 : signs.Count(file => file.Any(limit.Signs.Contains))))
                .Where(limit => limit.Showing > 0)
                .Select(limit => $"{limit.Name} ({ReportText.Counted(limit.Showing, "file")})")];
            var others = extractor.Help.DoesNotSee.Count - named.Count;

            if (others > 0)
            {
                named.Add($"none of its {others.ToString(CultureInfo.InvariantCulture)} {(named.Count > 0 ? "other kinds" : "kinds")}");
            }

            if (named.Count > 0)
            {
                said.Add($"{extractor.Language} {string.Join(", ", named)}");
            }
        }

        return said.Count == 0 ? [] : [$"{Limits}{string.Join("; ", said)}"];
    }

    /// <summary>What the line of a <c>sites</c> answer that names the limits of its files' languages begins with.</summary>
    internal const string Limits = $"cannot be followed in these files ('help {HelpTopicNames.CodebaseGraphLanguages}' says each kind): ";

    /// <summary>The kinds of <paramref name="files"/> - each path's by its name (<see cref="CodebaseGraphQueries.FileKind"/>), each once, in order - said in a coverage line.</summary>
    private static string KindsOf(IReadOnlyCollection<string> files)
        => string.Join(", ", files.Select(CodebaseGraphQueries.FileKind).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// The places one <c>sites</c> answer gives, each once. Every place passes the step's reads here - a definer, a node an
    /// edge reaches, a literal's place and a text hit alike - and one in a file they do not reach is left out and counted,
    /// so no source of places passes them by. Each place is the card of its node, with every way it decides - an edge's with
    /// how sure the surest edge that reaches it is, as the <c>node</c> operation says an edge - and the lines a literal or a
    /// text hit stands on beneath it; or a raw line where the graph read no node of the file.
    /// </summary>
    private sealed class SiteList(CodebaseGraphTool tool, CodebaseGraphQueries view)
    {
        private readonly Dictionary<string, Site> _sites = new(StringComparer.Ordinal);
        private readonly List<(string Path, long Line, string Said, bool Hit)> _raw = [];
        private readonly HashSet<string> _left = new(StringComparer.Ordinal);

        /// <summary>How many places were left out, each once: in files the step's reads do not reach.</summary>
        public int Left => _left.Count;

        /// <summary>The files the answer shows a place in, each once, in ordinal order: each place's node's, and each raw line's.</summary>
        public IReadOnlyList<string> Paths
            => [.. _sites.Values.Select(site => site.Card.Path).Concat(_raw.Select(raw => raw.Path)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        /// <summary>The node <paramref name="card"/> as a place that decides as <paramref name="how"/> says, where the step may read it.</summary>
        public void Add(GraphCard card, string how, string confidence = CodeConfidences.Exact)
            => Of(card)?.Say(how, confidence);

        /// <summary>The place of a literal that holds the data: under its node's card, where the step may read its file.</summary>
        public void AddLiteral(GraphLiteralPlace place)
        {
            if (place.Node is { } node)
            {
                Of(node)?.Hold(place.Path, place.Line);
            }
            else if (tool.MayRead(place.Path))
            {
                _raw.Add((place.Path, place.Line, GraphSiteHows.HoldsTheLiteral, false));
            }
            else
            {
                _left.Add($"{place.Path}:{place.Line.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        /// <summary>
        /// A line the text search found: under the card of the node at it where the graph holds what a language read of its
        /// file and a node there, and passed over where a literal there already says the place; a raw line else. The search
        /// reads only files the step may read.
        /// </summary>
        public void AddHit(AgentSearchHit hit, GraphTextScope scope)
        {
            var held = view.HeldPath(hit.Path) ?? hit.Path;

            if (scope.Reason is not (GraphTextReason.Unheld or GraphTextReason.Unread or GraphTextReason.Unextracted) && view.AtLine(held, (int)hit.Line) is { } card)
            {
                Of(card)?.Find(held, hit.Line);
                return;
            }

            _raw.Add((held, hit.Line, GraphSiteHows.Text, true));
        }

        /// <summary>How many places the answer gives.</summary>
        public int Count => _sites.Count + _raw.Count;

        /// <summary>The places by file (<see cref="GraphLines.ByFile"/>): each declaration with every way it decides, then the lines a literal or a hit of the text stands on in it.</summary>
        public IReadOnlyList<GraphSection> Sections()
            => Count == 0 ? [] : [Section(null, GraphLines.ByFile(_sites.Values.SelectMany(site => site.Places(view)).Concat(_raw.Select(raw => new GraphListed(raw.Path, (null, string.Empty), (int)raw.Line, raw.Said) { Hit = raw.Hit }))), int.MaxValue)];

        /// <summary>The place of <paramref name="card"/>'s node, made where it is first named; null where the step's reads do not reach its file, counted once.</summary>
        private Site? Of(GraphCard card)
        {
            if (!tool.Reads(card))
            {
                _left.Add(card.Id);
                return null;
            }

            if (!_sites.TryGetValue(card.Id, out var site))
            {
                _sites[card.Id] = site = new Site(card);
            }

            return site;
        }

        /// <summary>One node's place: its card, every way it decides with how sure each is, and the lines a literal or a text hit stands on in it.</summary>
        private sealed class Site(GraphCard card)
        {
            private readonly Dictionary<string, string> _hows = new(StringComparer.Ordinal);
            private readonly List<(string Path, long Line, bool Hit)> _lines = [];
            private readonly HashSet<(string Path, long Line)> _held = [];

            public GraphCard Card { get; } = card;

            /// <summary>One more way it decides, at <paramref name="confidence"/>: the surest of those it was said by.</summary>
            public void Say(string how, string confidence)
                => _hows[how] = _hows.TryGetValue(how, out var was) ? CodeConfidences.Surer(was, confidence) : confidence;

            /// <summary>A literal that holds the data, on its line.</summary>
            public void Hold(string path, long line)
            {
                _held.Add((path, line));
                _lines.Add((path, line, false));
            }

            /// <summary>A line of text that holds the data - passed over where a literal there already says the place.</summary>
            public void Find(string path, long line)
            {
                if (_held.Contains((path, line)))
                {
                    return;
                }

                _lines.Add((path, line, true));
            }

            /// <summary>
            /// Where it stands, with every way it decides in the order <see cref="GraphSiteHows.All"/> says them, each edge's of other than exact with how sure it is; and each line a literal or
            /// a hit of the text stands on in it.
            /// </summary>
            public IEnumerable<GraphListed> Places(CodebaseGraphQueries on)
            {
                var hows = GraphSiteHows.All
                    .Where(_hows.ContainsKey)
                    .Select(how => string.Equals(_hows[how], CodeConfidences.Exact, StringComparison.Ordinal) ? how : $"{how} ({_hows[how]})")
                    .ToList();

                return (hows.Count == 0 ? [] : new[] { Place(on, Card, string.Join(", ", hows)) })
                    .Concat(_lines.Distinct().Select(line => new GraphListed(line.Path, Called(on, Card), (int)line.Line, line.Hit ? GraphSiteHows.Text : GraphSiteHows.HoldsTheLiteral) { Hit = line.Hit }));
            }
        }
    }

    /// <summary>
    /// The text searches one answer adds, each word once: their hits as sections of their own, each at the text
    /// fallback's size a page, and the notes of what they found nothing for or did not read, said where the answer ends.
    /// </summary>
    private sealed class Searches(CodebaseGraphTool tool)
    {
        private readonly HashSet<(string Word, string? Scope)> _words = [];

        /// <summary>The hits' sections, in the order the words were searched.</summary>
        public List<GraphSection> Sections { get; } = [];

        /// <summary>The notes the searches end the answer with.</summary>
        public List<string> Notes { get; } = [];

        /// <summary>Searches <paramref name="word"/>, written after <paramref name="scope"/> where that is given, where no search of this answer searched it so.</summary>
        public async Task AddAsync(string word, string? scope, CancellationToken cancellationToken)
        {
            if (!_words.Add((word.Trim(), scope)))
            {
                return;
            }

            var searched = await tool.SearchAsync(word, cancellationToken, scope: scope).ConfigureAwait(false);
            Sections.AddRange(searched.SectionsOf(word));
            Notes.AddRange(searched.NoHitsOf(word));
            Notes.AddRange(searched.Notes);
        }
    }

    private async Task<GraphToolAnswer> OneEditAtATimeAsync(JsonObject input, CancellationToken cancellationToken)
    {
        await _editing.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await EditAsync(input, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _editing.Release();
        }
    }

    private const string Edited = "edited '";
    private const string EditedIn = "' in '";
    private const string EditedEnds = "'; ";

    /// <summary>The file an <c>edit</c>'s answer says it wrote; null for an answer that says none.</summary>
    /// <param name="answer">The answer, as the call was given it.</param>
    public static string? PathEdited(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        var from = answer.IndexOf(Edited, StringComparison.Ordinal);
        var ends = from < 0 ? -1 : answer.IndexOf(EditedEnds, from, StringComparison.Ordinal);
        var begins = ends < 0 ? -1 : answer.LastIndexOf(EditedIn, ends, ends - from, StringComparison.Ordinal);

        return begins < 0 ? null : answer[(begins + EditedIn.Length)..ends];
    }

    private async Task<GraphToolAnswer> EditAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbol = Str(input, "symbol")!;
        var hash = Str(input, "hash")!.TrimStart('#');
        var text = Str(input, "text")!;

        var view = Queries;

        if ((Resolved(view, symbol) ?? LaidNamed(symbol)) is not { } card)
        {
            return await UnresolvedAsync(input, view, GraphOp.Edit, symbol, cancellationToken).ConfigureAwait(false);
        }

        if (!Same(card.Hash, hash)
            && view.Parts(card.Id).FirstOrDefault(part => Same(part.Hash, hash) && Reads(part)) is { } named)
        {
            card = named;
        }

        if (card.Hash is null)
        {
            return Said($"'{ReportText.Printable(card.Qualified)}' is a whole file, and no declaration an edit replaces: edit a declaration in it");
        }

        // The file is written where the runtime's own tools may write it, and never through a link: one put along its path
        // since the view was read is refused as theirs is.
        if (_places.Write(FullOf(card.Path)).Denied is { } denied)
        {
            return new GraphToolAnswer(denied.Reason, GraphToolOutcome.Refused, card.Path, denied);
        }

        // An edit answers the card its file's new extract gives, and finds a node that moved by it: a view it cannot check again is no view to edit by.
        if (checkAgain is null)
        {
            return Said("edit is not run here: it needs the step's view, which this tool cannot check again");
        }

        var (reading, digest, why) = await ReadBytesAsync(card.Path, cancellationToken, text).ConfigureAwait(false);

        if (reading is null)
        {
            return Said(why!);
        }

        var now = Hash(CodeFileText.Lines(reading.Text!.Text), card);

        // The node may only have moved since the view was read: its file is read again, and the hash compared where it stands now.
        if (!Same(now, hash))
        {
            if ((await DeclaredNowAsync(card.Path, cancellationToken).ConfigureAwait(false)).FirstOrDefault(one => one.Id == card.Id) is not { } found)
            {
                return Said($"'{ReportText.Printable(card.Qualified)}' is no longer declared in '{ReportText.Printable(card.Path)}': find it again");
            }

            card = found;
            (reading, digest, why) = await ReadBytesAsync(card.Path, cancellationToken, text).ConfigureAwait(false);

            if (reading is null)
            {
                return Said(why!);
            }

            now = Hash(CodeFileText.Lines(reading.Text!.Text), card);

            // Optimistic concurrency: the lines are written only where they are the ones the agent saw.
            if (!Same(now, hash))
            {
                return Said([$"'{ReportText.Printable(card.Qualified)}' changed since you saw it (#{ReportText.Printable(hash)}, now #{now}, lines {card.Start}-{card.End}): read it again and edit with the new hash", GraphLines.Of(card with { Hash = now })]);
            }
        }

        var edited = EditedText.Of(reading.Text!);
        var was = edited.LineCount;
        edited.ReplaceLines(card.Start, card.End, text);
        var moved = edited.LineCount - was;
        var (bytes, unwritten) = edited.Written();

        if (bytes is null)
        {
            return Said($"'{ReportText.Printable(card.Path)}' is not changed: {ReportText.Printable(unwritten!)}");
        }

        // Where it lands decided again before a byte is written, as the runtime's own writes are (AgentFiles.Write).
        if (_files.Write(_places.Paths.WritableRootOf(FullOf(card.Path)), FullOf(card.Path), bytes, landing => _places.Opened(landing, write: true).Denied, HeldBaseline.Of(digest), cancellationToken) is { } landed)
        {
            return new GraphToolAnswer(landed.Reason, GraphToolOutcome.Refused, card.Path, landed);
        }

        var after = await DeclaredNowAsync(card.Path, cancellationToken).ConfigureAwait(false);
        var written = card.End - card.Start + 1 + moved;
        var shift = moved == 0 ? "no later declaration moved" : $"the file's later declarations moved {ReportText.Counted(Math.Abs(moved), "line")} {(moved > 0 ? "down" : "up")}";
        var held = after.Where(one => one.Start >= card.Start && one.Start < card.Start + written).Select(one => "  " + GraphLines.Of(one)).ToList();
        var qualified = ReportText.Printable(card.Qualified);
        var path = ReportText.Printable(card.Path);
        IReadOnlyList<string> said = after.FirstOrDefault(one => one.Id == card.Id) is { } refound ? [GraphLines.Of(refound)]
            : written == 0 ? [$"the new lines are none: '{qualified}' is gone from '{path}'"]
            : held.Count == 0 ? [$"the new lines no longer declare '{qualified}', nor anything else"]
            : [$"the new lines no longer declare '{qualified}'; they hold:", .. held];

        // A write is no paged read: its answer is one page, said once the write is done - the declarations its lines
        // hold, or, where they pass one page, how many, and the read that pages them.
        var leading = $"{Edited}{qualified}{EditedIn}{path}{EditedEnds}{shift}";
        var answer = OnePage([leading, .. said], $"edit {ReportText.Printable(symbol)}")
            ?? Said([leading, $"the new lines no longer declare '{qualified}'; they hold {ReportText.Counted(held.Count, "declaration")}: outline '{path}' to read them"]);

        return answer with
        {
            Outcome = GraphToolOutcome.Wrote,
            Path = card.Path,
            Facts = new GraphToolFacts([], [], [card.Id], GraphWrittenLines.Of(card.Path, card.Start, written, CodeFileText.Lines(edited.Text))),
            Viewed = [new GraphFileRead(card.Path, FileContentHash.Of(bytes))],
        };
    }

    /// <summary>
    /// The view after the files at <paramref name="paths"/> are checked again, which the tool answers from from then on -
    /// the one owner of a check the tool makes again, every file a call checks again given it in one check, so a call pays
    /// for the files it checks and one view, never a view a file: one check at a time, so a view a later check left is never
    /// put back by an earlier one.
    /// </summary>
    private async Task<CodebaseGraphQueries> ExtractedAgainAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var again = checkAgain ?? throw new InvalidOperationException("a view is checked again only by a tool given how to check again");
        await _since.Taking.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return again.Held.Take(await again.Check(paths, cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            _since.Taking.Release();
        }
    }

    /// <summary>How many writes the tool was told of: a sync that reads it before it lists the tree takes in each of them (<see cref="RefreshAsync"/>).</summary>
    internal long Writes => _since.Writes;

    /// <summary>Tells the tool that the files at <paramref name="paths"/>, absolute, were written: what is said of one from now on is read from it as it stands, until a sync took it in.</summary>
    internal void WrittenOver(IReadOnlyList<string> paths)
    {
        var at = _since.Write();

        foreach (var path in paths.Select(PathOf).OfType<string>())
        {
            _since.Written[path] = at;
        }
    }

    /// <summary>What is laid of the file at <paramref name="path"/>, where it was read since the file's last write; null otherwise.</summary>
    private IReadOnlyList<GraphCard>? LaidOf(string path)
        => _since.Laid.TryGetValue(path, out var laid) && laid.At >= _since.Written.GetValueOrDefault(path) ? laid.Cards : null;

    /// <summary>Whether the file at <paramref name="path"/> was written and not read since.</summary>
    private bool Unlaid(string path) => _since.Written.ContainsKey(path) && LaidOf(path) is null;

    /// <summary>
    /// What the file at <paramref name="path"/> declares as it stands now, each with its lines and its hash: read alone where the tool may
    /// (<see cref="CodebaseGraphCheckAgain.Alone"/>), waiting for no sync, else by a check of the file; none where it does not read.
    /// </summary>
    private async Task<IReadOnlyList<GraphCard>> DeclaredNowAsync(string path, CancellationToken cancellationToken)
    {
        if (checkAgain?.Alone is not { } alone)
        {
            return (await ExtractedAgainAsync([path], cancellationToken).ConfigureAwait(false)).OutlineFile(path) ?? [];
        }

        await LayAsync(alone, [path], cancellationToken).ConfigureAwait(false);
        return LaidOf(path) ?? [];
    }

    /// <summary>Reads each file of <paramref name="paths"/> alone and lays what it declares over the view's; nothing is laid of one that does not read.</summary>
    private async Task LayAsync(Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, FileExtract>>> alone, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var at = Writes;
        var read = await alone(paths, cancellationToken).ConfigureAwait(false);

        foreach (var path in paths)
        {
            _since.Laid[path] = (read.TryGetValue(path, out var extract) ? Queries.Laid(path, extract) : [], at);
        }
    }

    /// <summary>The declaration <paramref name="symbol"/> names - by its handle, its id or its qualified name - among those of files read alone since the view was made; null where none, or more than one, is named so, or its file is one the step's reads do not reach.</summary>
    private GraphCard? LaidNamed(string symbol)
    {
        var named = _since.Laid.Values.SelectMany(laid => laid.Cards).Where(card => (card.Handle == symbol || card.Id == symbol || card.Qualified == symbol) && Reads(card)).Take(2).ToList();
        return named is [var one] ? one : null;
    }

    /// <summary>
    /// The view the tool answers from from now on: the one <paramref name="read"/> gives - what the sync after a write or a
    /// command of another tool's left - read under the one lock an edit's and a moved body's extraction take, so a view an
    /// earlier read gave never replaces one a later read gave. Where nothing may be synced (the verb), nothing changes.
    /// </summary>
    /// <param name="read">Reads the view as it now stands.</param>
    /// <param name="through">The writes the view holds: those told by the time its sync listed the tree (<see cref="Writes"/>).</param>
    /// <param name="cancellationToken">Stops the wait and the read.</param>
    public async Task RefreshAsync(Func<CancellationToken, Task<CodebaseGraphQueries>> read, long through, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (checkAgain is not { } again)
        {
            return;
        }

        await _since.Taking.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            again.Held.Take(await read(cancellationToken).ConfigureAwait(false));

            // What each write the view holds left is taken in; what was laid of a file written since stands over the view still.
            foreach (var (path, _) in _since.Written.Where(written => written.Value <= through))
            {
                _since.Written.TryRemove(path, out _);
            }

            foreach (var (path, _) in _since.Laid.Where(laid => laid.Value.At <= through && !_since.Written.ContainsKey(laid.Key)))
            {
                _since.Laid.TryRemove(path, out _);
            }
        }
        finally
        {
            _since.Taking.Release();
        }
    }

    /// <summary>
    /// <c>wholeFile</c>: the narrowing of reads lifted for one file the view holds as parsed, for the rest of the step - an
    /// escape stated, with the lines and the tokens the view read the file as and the agent's reason. A path the view does
    /// not hold as parsed - none there, binary, a file no implementation reads - is a misuse, said, for no read of it is
    /// narrowed; and so is one the step's reads do not reach.
    /// </summary>
    private GraphToolAnswer WholeFile(JsonObject input)
    {
        var path = Str(input, "path")!;
        var reason = Str(input, "reason")!;

        if (Held(path) is not { } held || !Queries.Parsed(held) || Queries.FileAt(held) is not { Lines: > 0 and var lines } file)
        {
            return Usage($"the view holds no file it parsed at '{ReportText.Printable(path)}': wholeFile lifts the narrowing of a file the graph parsed, and no whole read of any other is narrowed");
        }

        if (!MayRead(held))
        {
            return Usage($"'{ReportText.Printable(held)}' is a file your reads do not reach");
        }

        _lifted.TryAdd(held, true);

        return Said([$"the narrowing of reads is lifted for '{ReportText.Printable(held)}' for the rest of this step: {ReportText.Printable(reason)}"]) with
        {
            Escape = new GraphEscapeLine(held, lines, EstimatedTokens.OfBytes(file.Bytes), GraphEscapeLine.Stated, reason),
        };
    }

    /// <summary>
    /// The node <paramref name="symbol"/> names where it names one the step may read; null otherwise. A node whose part that
    /// speaks for it is in a file the step may not read is not served by another part: its edges come from that part too.
    /// </summary>
    private GraphCard? Resolved(CodebaseGraphQueries view, string symbol) => view.Resolve(symbol) is GraphResolve.Found found && Reads(found.Card) ? found.Card : null;

    /// <summary>
    /// What a symbol that names no one node the step reads is answered with: its candidates, or a text search for it - in
    /// pages as any read's answer, the search made by the page that computes the answer. An <c>edit</c> is no read: its
    /// answer is one page, and where the candidates or the lines that hold the name pass one, it says how many and the read
    /// that pages them.
    /// </summary>
    private async Task<GraphToolAnswer> UnresolvedAsync(JsonObject input, CodebaseGraphQueries view, GraphOp op, string symbol, CancellationToken cancellationToken)
    {
        var printed = ReportText.Printable(symbol);
        var asked = $"{NameOf(op)} {printed}";

        switch (view.Resolve(symbol))
        {
            case GraphResolve.Candidates candidates:
                var (kept, left) = Readable(candidates.Cards);
                var many = $"'{printed}' is not one name: {ReportText.Counted(kept.Count, "node")} carry it - ask again by a handle";
                var named = new GraphAnswer([many], [Section(null, [.. kept.Select(card => new GraphEntry(GraphLines.Of(card)))], FindLines)], Notes(left), [], []) { IsNoAnswer = true };

                return op == GraphOp.Edit
                    ? OnePage(named, asked) ?? Said([$"{many}; node '{printed}' gives them"])
                    : await PagedAsync(input, view, op, new JsonObject { ["symbol"] = symbol }, asked, (on, token) => Task.FromResult(named), cancellationToken).ConfigureAwait(false);

            case GraphResolve.Found:
                return op == GraphOp.Edit ? Said([$"'{printed}' is in a file your reads do not reach"]) : Said(input, asked, $"'{printed}' is in a file your reads do not reach");

            default:
                var none = NoNode(view, symbol);

                async Task<GraphAnswer> SearchedAsync(CodebaseGraphQueries on, CancellationToken token)
                {
                    var searched = new Searches(this);

                    if (Simple(symbol) is { } name)
                    {
                        await searched.AddAsync(name, Scoped(symbol)?.Scope, token).ConfigureAwait(false);
                    }

                    return (new GraphAnswer([none], searched.Sections, searched.Notes, [], []) { IsNoAnswer = true }).Partly(on.NotBound.Of(new(null) { Declarations = true, MayRead = MayRead }), 0);
                }

                return op == GraphOp.Edit
                    ? OnePage(await SearchedAsync(view, cancellationToken).ConfigureAwait(false), asked) ?? Said([$"{none}; node '{printed}' gives the lines that hold its name"])
                    : await PagedAsync(input, view, op, new JsonObject { ["symbol"] = symbol }, asked, SearchedAsync, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What a body says, in its stream, of a symbol that names no one node the step reads - its candidates, or that its
    /// file is one the reads do not reach, or that the view holds no node of it - and the word its text search is for,
    /// where one is searched: a name the view does not hold.
    /// </summary>
    private (IReadOnlyList<GraphEntry> Said, string? Searched, string? Scope) Unresolved(CodebaseGraphQueries view, string symbol)
    {
        var printed = ReportText.Printable(symbol);

        switch (view.Resolve(symbol))
        {
            case GraphResolve.Candidates candidates:
                var (kept, left) = Readable(candidates.Cards);

                return ([
                    new GraphEntry($"'{printed}' is not one name: {ReportText.Counted(kept.Count, "node")} carry it - ask again by a handle", Lines: 0),
                    .. kept.Select(card => new GraphEntry(GraphLines.Of(card), Lines: 0)),
                    .. Notes(left).Select(note => new GraphEntry(note, Lines: 0))], null, null);

            case GraphResolve.Found:
                return ([new($"'{printed}' is in a file your reads do not reach", Lines: 0)], null, null);

            default:
                return ([new(NoNode(view, symbol), Lines: 0)], Simple(symbol), Scoped(symbol)?.Scope);
        }
    }

    /// <summary>That the view holds no node <paramref name="symbol"/> names; and, where the type it is written after is one the step may read, that the type is there, so what is wrong is the member's name.</summary>
    private string NoNode(CodebaseGraphQueries view, string symbol)
    {
        var none = $"'{ReportText.Printable(symbol)}' is not a node the view holds";

        return Scoped(symbol) is { } scoped && view.Declared(scoped.Written) is { Count: > 0 } types && types.All(card => card.Kind == CodeNodeKinds.Type && Reads(card))
            ? $"{none}: '{ReportText.Printable(scoped.Written)}' is, and outline gives its members"
            : none;
    }

    /// <summary>What a text search gave: its hits as entries, and the notes of what it did not read.</summary>
    /// <param name="Hits">The hits, each one line - entries of a section of their own, at the text fallback's size a page (<see cref="TextHits"/>).</param>
    /// <param name="Notes">The notes of the files the search did not read, said at the answer's end.</param>
    /// <param name="Scope">The name the word was written after, which each hit's line holds too; null where it was written alone.</param>
    /// <param name="Rest">How many more lines hold the word, and not <paramref name="Scope"/>.</param>
    private sealed record Searched(IReadOnlyList<GraphEntry> Hits, IReadOnlyList<string> Notes, string? Scope = null, long Rest = 0)
    {
        /// <summary>What each hit's line holds, as the answer says it.</summary>
        private string Of(string word) => $"'{ReportText.Printable(word.Trim())}'{(Scope is null || (Hits.Count == 0 && Rest == 0) ? string.Empty : $" and '{ReportText.Printable(Scope)}'")}{HeldAs}";

        /// <summary>A search that gave nothing and said nothing.</summary>
        public static Searched None { get; } = new([], []);

        /// <summary>The answer's sections of the hits: one, captioned with what it holds.</summary>
        public IReadOnlyList<GraphSection> SectionsOf(string word)
            => Hits.Count == 0 ? [] : [new GraphSection($"text: lines that hold {Of(word)}", Hits, TextHits)];

        /// <summary>The notes that end an answer whose search gave nothing, where the word was one to search, or gave lines that hold the word alone.</summary>
        public IReadOnlyList<string> NoHitsOf(string word)
            => [
                .. Hits.Count == 0 && word.Trim().Length > 0 ? [$"text: no line holds {Of(word)}"] : (IReadOnlyList<string>)[],
                .. Rest > 0 ? [WithoutScope(Rest, word.Trim(), Scope!)] : (IReadOnlyList<string>)[],
            ];
    }

    /// <summary>That <paramref name="rest"/> more lines hold <paramref name="word"/> and not the name it was written after, and what gives them.</summary>
    private static string WithoutScope(long rest, string word, string scope)
        => $"{ReportText.Counted(rest, "more line")} hold '{ReportText.Printable(word)}' without '{ReportText.Printable(scope)}': sites '{ReportText.Printable(word)}' gives them";

    /// <summary>How a line of the text search holds the name, said where its lines are and where there are none.</summary>
    private const string HeldAs = " (whole word, same case)";

    /// <summary>The lines that hold <paramref name="name"/> as a whole word (<see cref="GraphWord.Whole"/>), case-sensitive, as <c>search_files</c> searches - the text a not-sure answer adds, and the notes of what it did not read.</summary>
    /// <param name="name">The name to search for.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <param name="within">What the answer is narrowed to, and its search with it; the whole tree where it is null.</param>
    /// <param name="scope">The name it is written after, where it is: a line that holds the last name alone is most often another's, so those are counted and not given.</param>
    private async Task<Searched> SearchAsync(string name, CancellationToken cancellationToken, Narrowed? within = null, string? scope = null)
    {
        var word = name.Trim();

        if (word.Length == 0)
        {
            return Searched.None;
        }

        // No bound on the hits, nor on a file's bytes, nor on a hit's line: the answer's pages hold them all, at the text
        // fallback's size a page, a line wider than a page given in pieces.
        var hits = new List<AgentSearchHit>();
        var rest = 0L;
        var whole = GraphWord.Whole(word);
        var after = scope is null ? null : GraphWord.Whole(scope);
        var search = await TextSearchAsync(
            Queries,
            _ => line => whole.In(line),
            take: within?.Files is null ? null : within.Holds,
            hit =>
            {
                if (after?.In(hit.Text) == false)
                {
                    rest++;
                    return;
                }

                hits.Add(hit);
            },
            read: null,
            cancellationToken).ConfigureAwait(false);

        return new(
            [.. hits.Select(hit => new GraphEntry("  " + HitLine(hit.Path, hit), Lines: 1, Hit: true))],
            [.. search.LeftOut(ReportText.Printable)],
            scope,
            rest);
    }

    /// <summary>
    /// The one text search the tool runs, the text fallback's and a <c>sites</c> answer's alike - each line asked by what
    /// <paramref name="holdsIn"/> gives for its file whether it holds what is searched for: every file under
    /// <paramref name="view"/>'s tree that <paramref name="take"/> takes, where one is given, by the path the tree's listing
    /// names it by - the one path the file is told by, each hit handed to <paramref name="found"/> and each file read to its
    /// end to <paramref name="read"/> naming it so - and the step may read: held to the tree as well as to what the graph may
    /// read, for the search decides again where each file it opened stands, and a link put on its way since may lead out of
    /// the tree, where no relative path reads.
    /// </summary>
    private async Task<AgentSearch> TextSearchAsync(CodebaseGraphQueries view, Func<string, Func<string, bool>> holdsIn, Func<string, bool>? take, Action<AgentSearchHit> found, Action<string>? read, CancellationToken cancellationToken)
    {
        bool PassedOver(string path) => _places.PassedOver?.Invoke(Path.Combine(view.Tree, path.Replace('/', Path.DirectorySeparatorChar))) == true;

        var search = await _files.SearchAsync(
            view.Tree,
            holdsIn,
            path => !PassedOver(path) && (take is null || take(path)),
            0,
            file => _places.Read(file).Denied is null,
            opened => _places.Opened(opened, write: false).Denied is null,
            (hit, _) =>
            {
                found(hit);
                return ValueTask.CompletedTask;
            },
            read,
            cancellationToken,
            CharsetsNow()).ConfigureAwait(false);

        return search with { Listing = search.Listing.Without(PassedOver) };
    }

    /// <summary>
    /// Of the file <paramref name="listed"/>, whether a line holds what <paramref name="searched"/> asks, the search read by the
    /// file (<see cref="GraphSitesSearch.OfFile(string, CodeText)"/>) once its first line - the first asked, for each is asked in order - is read
    /// with its name, so a file its name says no language of is searched as the one that line says runs it.
    /// </summary>
    /// <param name="searched">The search, as no file decided it.</param>
    /// <param name="listed">The file, by the path the tree's listing names it by.</param>
    private static Func<string, bool> ByFirstLine(GraphSitesSearch searched, string listed)
    {
        Func<string, bool>? holds = null;

        return line =>
        {
            if (holds is null)
            {
                using var first = CodeText.Of(line);
                holds = searched.OfFile(listed, first).Holds;
            }

            return holds(line);
        };
    }

    /// <summary>How a text hit is said, the line's place - <paramref name="path"/>, as the view holds it where it does - and the line itself.</summary>
    private static string HitLine(string path, AgentSearchHit hit) => $"{ReportText.Printable(path)}:{hit.Line.ToString(CultureInfo.InvariantCulture)} {hit.Text.Trim()}";

    /// <summary>
    /// The file at <paramref name="path"/> read whole, in its encoding, or why it is not: a place the runtime's own tools
    /// may not read (<see cref="DecidedPlaces.Read"/>) - a link put along it since the view was read that leads out of the tree or
    /// to a place in it the policy refuses, by its path or, once opened, by where the open file stands (<see cref="DecidedPlaces.Opened"/>) (<see cref="AgentFiles.ReadAsync"/>) - none there, or no text
    /// this tool reads. A file is read whole whatever it holds: a body serves every line the graph declares.
    /// </summary>
    private async Task<(EncodedTextReading? Reading, string? Why)> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        var (reading, _, why) = await ReadBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return (reading, why);
    }

    /// <summary>
    /// The file at <paramref name="path"/> read as <see cref="ReadFileAsync"/> reads it, with the digest of the bytes it was read from: one of another character set in the one that is said of
    /// it (<see cref="CharsetOf"/>) - by <paramref name="charsets"/>, where a call that reads several files asked it once for them all -, and where <paramref name="given"/> is to be put into it, as one that is written with that (<see cref="EncodedText.ReadFor"/>).
    /// </summary>
    private async Task<(EncodedTextReading? Reading, string? Digest, string? Why)> ReadBytesAsync(string path, CancellationToken cancellationToken, string? given = null, Func<string, Func<CharacterSet?>?>? charsets = null)
    {
        var confined = _places.Read(FullOf(path));

        if (confined.Full is not { } full)
        {
            return (null, null, confined.Denied!.Reason);
        }

        if (_fileSystem.StandingOf(full) is null)
        {
            return (null, null, $"there is no file at '{ReportText.Printable(path)}'");
        }

        var read = await _files.ReadAsync(full, long.MaxValue, opened => _places.Opened(opened, write: false).Denied, cancellationToken).ConfigureAwait(false);

        if (read.Denied is { } moved)
        {
            return (null, null, moved.Reason);
        }

        var said = (charsets ?? CharsetsNow())(path);
        var reading = given is null ? EncodedText.Read(read.Bytes!, said) : EncodedText.ReadFor(read.Bytes!, given, said);
        return reading.IsRead ? (reading, FileContentHash.Of(read.Bytes!), null) : (null, null, $"'{ReportText.Printable(path)}' is {(reading.Binary ? "binary" : "no text this tool reads")}: {reading.Why}");
    }

    /// <summary>The lines of the file at <paramref name="path"/>, read fresh, with the digest of the bytes they were read from - what a page that serves them leaves as the file's view - or why they are not read.</summary>
    private async Task<(IReadOnlyList<string>? Lines, string? Digest, string? Why)> ReadLinesAsync(string path, CancellationToken cancellationToken, Func<string, Func<CharacterSet?>?>? charsets = null)
    {
        var (reading, digest, why) = await ReadBytesAsync(path, cancellationToken, charsets: charsets).ConfigureAwait(false);
        return (reading is null ? null : CodeFileText.Lines(reading.Text!.Text), digest, why);
    }

    /// <summary>The lines of <paramref name="body"/> as <c>body</c> gives them: a type's members' bodies left out unless <paramref name="full"/>, each member's signature kept.</summary>
    private static IEnumerable<(string Text, int? Number)> Shown(CodebaseGraphQueries view, GraphCard card, IReadOnlyList<string> body, bool full)
    {
        // A body is left out from the line its brace stands alone on, or from the line after the one it opens on - a
        // signature's own line (K&R, an arrow) is always kept.
        var gaps = !full && string.Equals(card.Kind, CodeNodeKinds.Type, StringComparison.Ordinal)
            ? [.. view.OutlineType(card.Id)
                .Where(member => member.BodyStart is { } bodyStart && string.Equals(member.Path, card.Path, StringComparison.Ordinal) && member.Start >= card.Start && member.End <= card.End && bodyStart >= card.Start && bodyStart - card.Start < body.Count)
                .Select(member => (From: body[member.BodyStart!.Value - card.Start].Trim() == "{" ? member.BodyStart!.Value : member.BodyStart!.Value + 1, member.End))
                .Where(gap => gap.From <= gap.End)]
            : new List<(int From, int End)>();

        for (var at = 0; at < body.Count; at++)
        {
            var line = card.Start + at;

            if (gaps.FirstOrDefault(gap => line >= gap.From && line <= gap.End) is { From: > 0 } gap)
            {
                if (line == gap.From)
                {
                    yield return ($"      … lines {gap.From.ToString(CultureInfo.InvariantCulture)}-{gap.End.ToString(CultureInfo.InvariantCulture)}, a member's body, left out; full: true gives them", null);
                }

                continue;
            }

            yield return (body[at], line);
        }
    }

    private static string Hash(IReadOnlyList<string> lines, GraphCard card)
        => card.Start < 1 || card.End < card.Start || card.End > lines.Count ? Gone : CodeGraphIds.HashOf(CodeGraphIds.Digest(lines, card.Start, card.End));

    /// <summary>The hash of a span the file no longer reaches: no lines to give, nor to replace.</summary>
    private const string Gone = "gone";

    /// <summary>
    /// Whether the hash a node's lines have <paramref name="now"/> is the one <paramref name="given"/>, character for character
    /// as its owner spells it (<see cref="CodeGraphIds.HashOf"/>): never where the node has none - a whole file - nor where
    /// its span is gone. The one place the tool compares a node's hash: what an edit was given, what a body serves.
    /// </summary>
    private static bool Same(string? now, string? given) => now is not null && now != Gone && string.Equals(now, given, StringComparison.Ordinal);

    /// <summary>
    /// The file the path <paramref name="path"/> names - relative to the tree the tool's view is of, with forward separators,
    /// as every answer of the tool names a file - as it stands in that tree, absolute: where an answer's file is read and
    /// written, and what a caller of the tool records a file the answer read or wrote as (<see cref="PathOf"/> the other way).
    /// </summary>
    /// <param name="path">A file of the view, relative to its tree.</param>
    public string FullOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Path.Combine(Queries.Tree, path.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// The file at <paramref name="full"/> by the path the tool's view names it by, relative to the tree the view is of
    /// (<see cref="CodebaseGraphQueries.PathOf"/>, under the tree's own rule of case): what a read of the runtime's - a
    /// range, a search's hits, a whole read the narrowing may take - asks the tool of the file it read, so the declarations it
    /// is given and its narrowing are the view's of that very file. Null where the file is beneath no tree of the view's: a
    /// file of another tree - the main checkout, for a reader whose view is its own tree - is no file the view says anything
    /// of, and is read as a file the graph does not parse.
    /// </summary>
    /// <param name="full">The file, absolute.</param>
    public string? PathOf(string full)
    {
        ArgumentNullException.ThrowIfNull(full);

        var view = Queries;
        return view.PathOf(full, _case ??= _places.Paths.ComparisonIn(view.Tree));
    }

    /// <summary>What says the character set of the file at <paramref name="path"/>, relative to the view's tree, there or not, where its bytes do not: the tree's builds, as they stand, else the set the view read it in; null where nothing does.</summary>
    /// <param name="path">The file, as the view names it.</param>
    internal Func<CharacterSet?>? CharsetOf(string path) => CharsetsNow()(path);

    /// <summary>What the builds say of it as the call that runs here began (<see cref="RunAsync"/>); null outside a call.</summary>
    private readonly AsyncLocal<Lazy<Func<string, Func<CharacterSet?>?>>?> _charsets = new();

    /// <summary>What says the character set of each file as <see cref="CharsetOf"/> does, for one call that reads several: the tree's builds are read once for them all.</summary>
    internal Func<string, Func<CharacterSet?>?> CharsetsNow()
        => _charsets.Value?.Value ?? charsetsOf?.Invoke() ?? (path => CharacterSet.Asked(Queries.Files.GetValueOrDefault(path)?.Charset));

    private bool Reads(GraphCard card) => MayRead(card.Path);

    /// <summary>Whether the file at <paramref name="path"/>, relative to the tree, may be read, as the policy answers its path: what a card of it is given or left out by.</summary>
    private bool MayRead(string path) => _places.Policy.Read(FullOf(path)).Refusal() is null;

    private (List<GraphCard> Kept, int Left) Readable(IReadOnlyList<GraphCard> cards)
    {
        var kept = cards.Where(Reads).ToList();
        return (kept, cards.Count - kept.Count);
    }

    /// <summary>The notes of nodes an answer left out because the step's reads do not reach their files.</summary>
    private static IReadOnlyList<string> Notes(int left) => left == 0 ? [] : [$"{ReportText.Counted(left, "node")} left out: in files your reads do not reach"];

    /// <summary>One section of an answer, of <paramref name="entries"/> at <paramref name="size"/> a page.</summary>
    private static GraphSection Section(string? caption, IReadOnlyList<GraphEntry> entries, int size) => new(caption, entries, size);

    /// <summary>
    /// The whole answer an operation computes, in the shape its pages read: what it begins with, its sections, the notes
    /// it ends with, the nodes its ask named and the files it served lines of.
    /// </summary>
    /// <param name="Leading">The lines the answer begins with, said on every page.</param>
    /// <param name="Sections">The answer's sections, in their order.</param>
    /// <param name="Trailing">The notes the answer ends with, said on its last page.</param>
    /// <param name="Nodes">The nodes the ask named, by their ids - what the answer's facts hold as asked.</param>
    /// <param name="Read">The files the answer served lines of, each with the digest of the bytes they were read from: what a page that gives a file's lines leaves as its view.</param>
    private sealed record GraphAnswer(
        IReadOnlyList<string> Leading,
        IReadOnlyList<GraphSection> Sections,
        IReadOnlyList<string> Trailing,
        IReadOnlyList<string> Nodes,
        IReadOnlyList<GraphFileRead> Read)
    {
        /// <summary>
        /// The view the answer ended on, where its computing moved off the one it began on - a body that extracted a moved
        /// node's file again goes on from the view that check left - and so the digest its result is kept under; null
        /// where it ended on the view it began on, and for one read from what an earlier page kept.
        /// </summary>
        public CodebaseGraphQueries? On { get; init; }

        /// <summary>What the answer may miss, a line each (<see cref="CodebaseGraphNotBound"/>); none where all that could be of it was bound and read.</summary>
        public IReadOnlyList<string> NotBound { get; init; } = [];

        /// <summary>Whether it only says that the symbol asked of is no one node: then nothing was answered that could be whole.</summary>
        public bool IsNoAnswer { get; init; }

        /// <summary>
        /// This answer, saying before anything it gives, or says there is none of, that it may miss what <paramref name="notBound"/> tells: after its first
        /// <paramref name="after"/> lines, which say what is asked of. One line is said there, on every page; several are counted there, and are its first section.
        /// </summary>
        public GraphAnswer Partly(IReadOnlyList<string> notBound, int after)
            => notBound.Count == 0 ? this : this with
            {
                NotBound = notBound,
                Leading = [.. Leading.Take(after), notBound.Count == 1 ? $"{NotWhole}: {notBound[0]}" : $"{NotWhole}, for {notBound.Count.ToString(CultureInfo.InvariantCulture)} reasons:", .. Leading.Skip(after)],
                Sections = notBound.Count == 1 ? Sections : [new GraphSection($"{NotWhole}:", [.. notBound.Select(line => new GraphEntry("  " + line, Lines: 0))], RelatedLines), .. Sections],
            };
    }

    /// <summary>How an answer begins that what is not bound, or was not read, may add to.</summary>
    internal const string NotWhole = "this answer may be partial";

    /// <summary>
    /// The answer of a read's page, from what <paramref name="compute"/> answers with or what an earlier page kept - all of
    /// it of the one view <paramref name="view"/> the call captured as it began, never of a view a sync hands the tool while
    /// it computes. Page 1 always computes the whole answer, and keeps it where it is more than one page - under the digest
    /// of the graph of the view the answer ended on (<see cref="CodebaseGraphQueries.Graph"/>, which the step's own writes
    /// move as a fold does): the one it began on, or the one a body's check of a moved node's file left - and never reads
    /// what was kept. A later page of the same ask, resolved as the tool resolves it, reads what was kept under the digest
    /// of the view it began on, so it is a page of that one answer; where what was kept is under another digest alone - the
    /// graph moved - or no result of page 1 reads, the answer is made again on the graph as it stands and the page says
    /// which. A page with nothing kept for it outside a conversation (the verb) is counted as it stands, as every page of
    /// the verb is.
    /// </summary>
    /// <param name="input">The call's input, its page member telling the page asked.</param>
    /// <param name="view">The view the call began on, captured once: what the answer is computed on and its kept result looked up by.</param>
    /// <param name="op">The operation.</param>
    /// <param name="ask">The ask as the tool resolved it - each node by its id, each file as the view holds it, each default filled in - that its key is made of.</param>
    /// <param name="asked">How the answer names what was asked, for a page past the last to say.</param>
    /// <param name="compute">Computes the whole answer on the view it is handed, where the page asked needs it: everything the answer is made of, its text searches among it.</param>
    /// <param name="cancellationToken">Stops the computing.</param>
    private async Task<GraphToolAnswer> PagedAsync(JsonObject input, CodebaseGraphQueries view, GraphOp op, JsonObject ask, string asked, Func<CodebaseGraphQueries, CancellationToken, Task<GraphAnswer>> compute, CancellationToken cancellationToken)
    {
        var page = Int(input, "page") ?? 1;
        var key = GraphPageStore.KeyOf(NameOf(op), ask);
        GraphAnswer? answer = null;
        PageLayout<GraphEntry>? layout = null;
        string? note = null;

        if (page > 1 && _pages is not null)
        {
            var found = _pages.Find(key, view.Graph);

            if (found.Kept is { } kept)
            {
                // A result the store holds is laid out into pages once: every later page of it is given from that layout.
                answer = new GraphAnswer(kept.Leading, kept.Sections, kept.Trailing, kept.Nodes, kept.Read);
                layout = _layouts.GetValue(kept, held => GraphPages.Lay(held.Sections, held.Leading, [.. held.Trailing, .. UnheldLines(view)], MostCharacters));
            }
            else
            {
                note = found.Moved ? GraphPages.Recounted : GraphPages.NotKept(found.Why);
            }
        }

        var computed = answer is null;
        answer ??= Masked(await compute(view, cancellationToken).ConfigureAwait(false));

        // The view the answer ended on: the one it began on, or the one a body's check of a moved node's file left.
        var ended = answer.On ?? view;

        layout ??= GraphPages.Lay(answer.Sections, answer.Leading, [.. answer.Trailing, .. UnheldLines(ended)], MostCharacters);
        var paged = layout.Page(page, asked, note);

        // A result of one page has no later page to read it: only a result of more is kept, and its page says where it could not be.
        if (computed && _pages is not null && layout.Pages > 1)
        {
            var keeping = new GraphPageKept(GraphPageKept.CurrentSchema, key, ended.Graph, _pages.Reads, asked, answer.Leading, answer.Sections, answer.Trailing, answer.Nodes, answer.Read);
            _layouts.AddOrUpdate(keeping, layout);

            if (_pages.Keep(keeping) is { } unkept)
            {
                paged = layout.Page(page, asked, note is null ? GraphPages.Unkept(unkept) : $"{note} · {GraphPages.Unkept(unkept)}");
            }
        }

        if (paged.Refusal is not null)
        {
            return new GraphToolAnswer(paged.Text, GraphToolOutcome.Usage) { Paging = paged };
        }

        // What the page gave is the page's own: the nodes and the files whose lines it served, a file viewed as its lines were read.
        var served = paged.Entries.Where(entry => entry.File is not null).ToList();
        var read = answer.Read.GroupBy(file => file.Path, StringComparer.Ordinal).ToDictionary(file => file.Key, file => file.First().Digest, StringComparer.Ordinal);

        var given = new GraphToolAnswer(paged.Text, GraphToolOutcome.Answered)
        {
            Facts = new GraphToolFacts(
                answer.Nodes.ToArray(),
                served.Where(entry => entry.Node is not null).Select(entry => entry.Node!).Distinct(StringComparer.Ordinal).ToArray(),
                [],
                Hits: paged.Entries.Count(entry => entry.Hit)),
            Viewed = [.. served.Select(entry => entry.File!).Distinct(StringComparer.Ordinal).Where(read.ContainsKey).Select(path => new GraphFileRead(path, read[path]))],
            Paging = paged,
            NotBound = answer.IsNoAnswer && answer.NotBound.Count == 0 ? null : answer.NotBound,
        };

        return PageOfAsk(given, op, key, page);
    }

    /// <summary>
    /// <paramref name="answer"/> with every line it shows masked by the run's secrets, where the tool is given them: its
    /// head and its notes, each section's caption, and each entry's text and the head it goes on under - what its pages
    /// give and what is kept of it. Its nodes and the files it read are named as the graph names them.
    /// </summary>
    private GraphAnswer Masked(GraphAnswer answer)
        => _mask is not { } mask ? answer : answer with
        {
            Leading = [.. answer.Leading.Select(mask.Redact)],
            Sections = [.. answer.Sections.Select(section => section with
            {
                Caption = section.Caption is null ? null : mask.Redact(section.Caption),
                Entries = [.. section.Entries.Select(entry => entry with { Text = mask.Redact(entry.Text), GoesOn = entry.GoesOn is null ? null : mask.Redact(entry.GoesOn) })],
            })],
            Trailing = [.. answer.Trailing.Select(mask.Redact)],
            NotBound = [.. answer.NotBound.Select(mask.Redact)],
        };

    /// <summary>
    /// <paramref name="answer"/>, where it answered <paramref name="page"/> past the first of <paramref name="op"/>'s answer
    /// kept under <paramref name="key"/> - the ask as the tool resolved it, keyed as a kept result is
    /// (<see cref="GraphPageStore.KeyOf"/>) - said as that page of that answer: the one maker of a page past the first, every
    /// operation's - a paged read's (<see cref="PagedAsync"/>) and <c>pack</c>'s, <c>changes</c>' and <c>map</c>'s alike - and
    /// so the one key of an answer a page is counted by, whoever counts it.
    /// </summary>
    /// <param name="answer">The answer the operation gave.</param>
    /// <param name="op">The operation.</param>
    /// <param name="key">The key of the ask as the tool resolved it, never the page (<see cref="GraphPageStore.KeyOf"/>).</param>
    /// <param name="page">The page asked, from 1.</param>
    internal static GraphToolAnswer PageOfAsk(GraphToolAnswer answer, GraphOp op, string key, int page)
        => page > 1 && answer.Outcome == GraphToolOutcome.Answered
            ? answer with { PageOf = new GraphPageAsk(NameOf(op), key, page) }
            : answer;

    /// <summary>
    /// A read's answer of one sentence: said as it is, with the notes every answer ends with - one page, so a page past it
    /// is refused with its range, as any answer's page past the last is.
    /// </summary>
    private GraphToolAnswer Said(JsonObject input, string asked, string text)
    {
        var paged = GraphPages.Assemble([], [text], UnheldLines(), Int(input, "page") ?? 1, asked, MostCharacters);

        return new GraphToolAnswer(paged.Text, paged.Refusal is null ? GraphToolOutcome.Answered : GraphToolOutcome.Usage) { Paging = paged };
    }

    /// <summary>A write's answer, or a sentence no page is asked of: its lines, said as they are, with the notes every answer ends with.</summary>
    private GraphToolAnswer Said(IReadOnlyList<string> lines)
    {
        var paged = GraphPages.Assemble([], lines, UnheldLines(), 1, "graph", MostCharacters);

        return new GraphToolAnswer(paged.Text, GraphToolOutcome.Answered) { Paging = paged };
    }

    /// <inheritdoc cref="Said(IReadOnlyList{string})"/>
    private GraphToolAnswer Said(string text) => Said([text]);

    /// <summary>
    /// A write's answer of <paramref name="lines"/>, the first said as its head and the rest as its entries, where all of
    /// it is one page; null where it is more, for a write's answer is never paged.
    /// </summary>
    private GraphToolAnswer? OnePage(IReadOnlyList<string> lines, string asked)
        => OnePage(new GraphAnswer([lines[0]], lines.Count == 1 ? [] : [Section(null, [.. lines.Skip(1).Select(line => new GraphEntry(line))], int.MaxValue)], [], [], []), asked);

    /// <summary>The first page of <paramref name="answer"/>, where all of it is one page; null where it is more.</summary>
    private GraphToolAnswer? OnePage(GraphAnswer answer, string asked)
    {
        var paged = GraphPages.Assemble(answer.Sections, answer.Leading, [.. answer.Trailing, .. UnheldLines()], 1, asked, MostCharacters);

        return paged.Pages > 1 ? null : new GraphToolAnswer(paged.Text, GraphToolOutcome.Answered) { Paging = paged };
    }

    private static string EdgeLine(GraphEdge edge)
        => (string.Equals(edge.Confidence, CodeConfidences.Exact, StringComparison.Ordinal) ? GraphLines.Of(edge.Card) : $"{GraphLines.Of(edge.Card)} | {edge.Confidence}") + GraphLines.Through(edge.Through);

    /// <summary>
    /// The simple name <paramref name="symbol"/> ends with, a text search's word; null where it names a file or a line of one, which no word is.
    /// The separators a symbol is written with - a colon, a dot, a backslash - read as dots outside a quoted name alone, so a
    /// key path's word is its last name, a quoted one's own text (<see cref="CodeKeyPaths.OutsideQuotedNames"/>).
    /// </summary>
    private static string? Simple(string symbol)
    {
        if (CodebaseGraphQueries.NamesAFile(symbol))
        {
            return null;
        }

        return CodeKeyPaths.LastName(CodeKeyPaths.OutsideQuotedNames(symbol, run => run.Replace(':', '.').Replace('\\', '.')));
    }

    /// <summary>
    /// What <paramref name="symbol"/> is written after, where it is written with a scope - <c>Order</c> of <c>Shop.Order.Total</c>, whole <c>Shop.Order</c> -, and its last name (<see cref="Simple"/>);
    /// null where it is written alone, or its last name is a quoted one.
    /// </summary>
    private static (string Scope, string Written, string Name)? Scoped(string symbol)
    {
        if (Simple(symbol) is not { Length: > 0 } name)
        {
            return null;
        }

        var dotted = symbol.Trim().Replace("::", ".", StringComparison.Ordinal).Replace(':', '.').Replace('\\', '.').TrimStart('.');
        var written = dotted.EndsWith("." + name, StringComparison.Ordinal) ? dotted[..^(name.Length + 1)] : string.Empty;

        return written.Length > 0 && Simple(written) is { Length: > 0 } scope ? (scope, written, name) : null;
    }

    /// <summary>
    /// The names <paramref name="input"/>'s <paramref name="member"/> holds, each once: an entry that names nothing as it is written is the names it holds parted by commas, where one of them names something, or by white space alone,
    /// where each does - a sentence that holds one name is no list of names.
    /// </summary>
    private static IReadOnlyList<string> SymbolsOf(CodebaseGraphQueries view, JsonObject input, string member = "symbols")
    {
        return [.. Strings(input, member).Select(symbol => symbol.Trim()).SelectMany(Names).Distinct(StringComparer.Ordinal)];

        IEnumerable<string> Names(string symbol)
        {
            if (CodebaseGraphQueries.QuotedValue(symbol) is not null || Holds(symbol))
            {
                return [symbol];
            }

            var listed = symbol.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return listed.Length > 1 ? listed.Any(Holds) ? listed : [symbol]
                : symbol.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } several && several.All(Holds) ? several : [symbol];
        }

        bool Holds(string symbol) => view.Resolve(symbol) is not GraphResolve.NotFound || view.OutsideNamed(symbol).Count > 0;
    }

    private static IEnumerable<GraphOp> Ordered(IEnumerable<GraphOp> ops) => ops.Order();

    /// <summary>
    /// Every member an operation reads, with what it is and what it holds - a whole number by its bounds alone, its least
    /// and its most together, its most the most an int holds, which the tool reads it as (<see cref="Int"/>), its type the
    /// <c>integer</c> they write; every other member by its type, which is never a whole number's, and <c>relation</c> by
    /// the choices it may hold too (<see cref="GraphMember"/>): the one table the schema is written from
    /// (<see cref="Schema"/>) and <see cref="Misused"/> holds an input to, at both of the tool's doors, each member through
    /// the whole schema it writes (<see cref="GraphMember.Schema"/>).
    /// </summary>
    private static IEnumerable<GraphMember> Described() =>
    [
        GraphMember.Of("query", GraphMemberType.String, "the words to match, split at case changes, underscores, digits and dots as a name is."),
        GraphMember.Of("kind", GraphMemberType.String, $"the one kind to keep: {string.Join(", ", CodeNodeKinds.Extracted)}."),
        GraphMember.Of("path", GraphMemberType.String, "a file's path, or, but for wholeFile, a directory's, relative to the tree with forward separators: of uses, find, node, related and impact, the files to keep."),
        GraphMember.Whole("page", 1, int.MaxValue, "which page of the answer to give, from 1; the first where it is left out."),
        GraphMember.Of("symbol", GraphMemberType.String, "a node: its handle, its id, a path:line, or a qualified or simple name."),
        GraphMember.Choice("relation", GraphRelations.All, $"which edge to follow: {string.Join("; ", GraphRelations.Described.Select(relation => $"{relation.Name}, {relation.Meaning}"))}."),
        GraphMember.Whole("depth", 1, int.MaxValue, "how many hops, from 1; 1 where it is left out."),
        GraphMember.Of("symbols", GraphMemberType.Array, "the nodes asked of, one or more, each a handle, an id or a name; of uses a quoted text too."),
        GraphMember.Of("also", GraphMemberType.Array, "names, each as one of symbols, each of which a member must use too."),
        GraphMember.Of("full", GraphMemberType.Boolean, "whether a type's members' bodies are given too."),
        GraphMember.Of("data", GraphMemberType.String, "the data whose deciding places are asked: a symbol as symbol accepts one - a node's handle, its id, a path:line, or a qualified or simple name - a key path, dotted - a key whose own name holds a dot or a bracket quoted in brackets, in double or single quotes, Logging.LogLevel[\"Microsoft.AspNetCore\"] or Logging.LogLevel['Microsoft.AspNetCore'], or with its names' own dots as they are, Logging.LogLevel.Microsoft.AspNetCore, which asks of every key it may mean - or as .NET's configuration writes one (Payments:TimeoutSeconds, Payments__TimeoutSeconds, Logging:LogLevel:Microsoft.AspNetCore), or a diagnostic id, a rule's selector as a rule writes it (.btn, #main), asked by its name as a class list writes it too, or a quoted literal, asked by its value alone."),
        GraphMember.Of("hash", GraphMemberType.String, "the node's hash as you last saw it; the edit is refused where its lines moved since."),
        GraphMember.Of("text", GraphMemberType.String, "the node's new lines."),
        GraphMember.Of("reason", GraphMemberType.String, "why the whole file is needed."),
    ];

    /// <summary>The JSON type a member that is no whole number holds, as the schema writes it - an array's items its texts' (<see cref="GraphMember.Schema"/>).</summary>
    private static string TypeName(GraphMemberType type) => type switch
    {
        GraphMemberType.String => "string",
        GraphMemberType.Boolean => "boolean",
        _ => "array",
    };

    /// <summary>The JSON type of a member that is no whole number - a whole number's is its bounds' (<see cref="GraphMember"/>).</summary>
    private enum GraphMemberType
    {
        /// <summary>A text.</summary>
        String,

        /// <summary>A boolean.</summary>
        Boolean,

        /// <summary>An array of texts.</summary>
        Array,
    }

    /// <summary>
    /// A member the tool's operations read: its name, what it is, and what it holds - a whole number by its bounds, its
    /// least and its most, which write its type, the schema's <c>integer</c> (<see cref="Bounded"/>); every other member by a
    /// type that is no whole number's (<see cref="GraphMemberType"/>), a text that may hold only some values by those
    /// choices too. Made only as one or the other (<see cref="Of"/>, <see cref="Choice"/>, <see cref="Whole"/>), so a member
    /// is a whole number exactly when it has bounds: none is an integer with no bounds, nor has bounds and another type; and
    /// only a text has choices.
    /// </summary>
    private sealed record GraphMember
    {
        private GraphMember(string name, string description, GraphMemberType? type, (int Least, int Most)? bounds, IReadOnlyList<string>? choices)
        {
            Name = name;
            Description = description;
            Type = type;
            Bounds = bounds;
            Choices = choices;
        }

        /// <summary>The member's name, as a call writes it.</summary>
        public string Name { get; }

        /// <summary>What it is, as the schema and a usage line say it.</summary>
        public string Description { get; }

        /// <summary>The type it holds; null exactly of a whole number, whose type its bounds write.</summary>
        public GraphMemberType? Type { get; }

        /// <summary>A whole number's least and most, together; null exactly of every other member.</summary>
        public (int Least, int Most)? Bounds { get; }

        /// <summary>The values a text that may hold only some holds one of; null where it may hold any of its type.</summary>
        public IReadOnlyList<string>? Choices { get; }

        /// <summary>A member that holds <paramref name="type"/>.</summary>
        /// <param name="name">Its name.</param>
        /// <param name="type">The type it holds.</param>
        /// <param name="description">What it is.</param>
        public static GraphMember Of(string name, GraphMemberType type, string description) => new(name, description, type, null, null);

        /// <summary>A text that holds one of <paramref name="choices"/>.</summary>
        /// <param name="name">Its name.</param>
        /// <param name="choices">The values it may hold.</param>
        /// <param name="description">What it is.</param>
        public static GraphMember Choice(string name, IReadOnlyList<string> choices, string description) => new(name, description, GraphMemberType.String, null, choices);

        /// <summary>A whole number from <paramref name="least"/> to <paramref name="most"/>.</summary>
        /// <param name="name">Its name.</param>
        /// <param name="least">The least it may be.</param>
        /// <param name="most">The most it may be.</param>
        /// <param name="description">What it is.</param>
        public static GraphMember Whole(string name, int least, int most, string description) => new(name, description, null, (least, most), null);

        /// <summary>
        /// The whole schema of what it holds, a new one at each ask, all a call's value of it is held to at either door: a
        /// whole number's from its bounds, the one writer of them (<see cref="Bounded"/>); an array's its type and its items,
        /// each a text; a text with choices its type and those choices; every other member's its type.
        /// </summary>
        public JsonObject Schema() => (Type, Bounds) switch
        {
            (_, { } held) => Bounded(held),
            (GraphMemberType.Array, _) => new JsonObject { ["type"] = TypeName(GraphMemberType.Array), ["items"] = new JsonObject { ["type"] = TypeName(GraphMemberType.String) } },
            ({ } type, _) when Choices is { } choices => new JsonObject { ["type"] = TypeName(type), ["enum"] = new JsonArray([.. choices.Select(choice => (JsonNode)choice)]) },
            ({ } type, _) => new JsonObject { ["type"] = TypeName(type) },
            _ => throw new System.Diagnostics.UnreachableException("A graph tool's member is made a whole number with its bounds, or another member with its type."),
        };
    }

    /// <summary>
    /// Why <paramref name="input"/> is no call of <paramref name="op"/> - a member it does not read, one the schema does not
    /// take (of the wrong type, an array holding other than texts, a relation that is none of the choices, a whole number
    /// that is none or is below its least or past its most), one it needs missing or empty - as its usage line; null where
    /// it is one. Every member given is held by the schema's own check of the whole schema the table writes it
    /// (<see cref="GraphMember.Schema"/>, <see cref="Schemas.JsonSchemaSubset.Problems(JsonNode, JsonNode?, string)"/>) - the
    /// one owner of its words, its type's, its items', its choices' and its bounds', as the agent's door says them
    /// (<c>$.symbols[1]: 3 is not a string</c>, <c>$.relation: "siblings" is not one of "callers", ...</c>): a whole number
    /// is an integer however large or however written, as the schema's <c>integer</c> reads one, so <c>2.5</c> or a text
    /// is said no integer, and one past an int past its most (<c>$.page: 2.5 is not an integer</c>, <c>$.page: 3000000000 is
    /// more than 2147483647, the most it may be</c>), the number named as the call wrote it and held exactly as written, in
    /// work linear in what it wrote, never made into its digits. Asked of the input alone, before any view is read: the
    /// runtime's schema check, written from the same table, holds an agent's call to it first, and this holds a person's
    /// <c>query-codebase-graph</c>, which hands its <c>--page</c> and <c>--depth</c> on as the JSON numbers they write, any
    /// other text as the text it is, and its <c>--relation</c> and <c>--depth</c> with whichever operation was asked, so this
    /// alone says which operation reads them and that a <c>related</c> needs its relation
    /// (<see cref="CodebaseGraphQueryService"/>).
    /// </summary>
    /// <param name="input">The call's input.</param>
    /// <param name="op">The operation it asks.</param>
    public static string? Misused(JsonObject input, GraphOp op)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (reads, needs) = Members(op);
        var extra = input.Select(member => member.Key).Where(name => name != "op" && !reads.Contains(name)).Select(ReportText.Printable).ToList();

        // The retired ways of going on are refused naming what took their place: a model meets one way to ask for more.
        if (extra.Count > 0)
        {
            return extra.All(name => name is "offset" or "limit") ? $"op '{Names[op]}' does not read {string.Join(", ", extra)}: an answer's further pages are asked by page, from 1"
                : extra is ["page"] ? $"op '{Names[op]}' does not read page: what it answers is one page, said once it is done"
                : $"op '{Names[op]}' does not read {string.Join(", ", extra)}: it reads {(reads.Count == 0 ? "nothing more" : string.Join(", ", reads))}";
        }

        // Every member is held by the schema's own check of the whole schema the table writes it, the one owner of its words at
        // both doors.
        foreach (var member in Described())
        {
            if (input[member.Name] is { } given && Schemas.JsonSchemaSubset.Problems(member.Schema(), given, $"$.{member.Name}") is [var problem, ..])
            {
                return $"{problem}: {member.Description}";
            }
        }

        if (needs.FirstOrDefault(name => input[name] is null) is { } missing)
        {
            return $"op '{Names[op]}' needs {missing}: {Described().First(member => member.Name == missing).Description}";
        }

        // A name that names nothing is no request: said, never thrown at the lookups - nor is a quoted data whose value is none.
        if (new[] { "query", "kind", "symbol", "path", "hash", "reason", "data" }.FirstOrDefault(name => input[name] is not null && string.IsNullOrWhiteSpace(Str(input, name))) is { } blank)
        {
            return $"{blank} is empty: {Described().First(member => member.Name == blank).Description}";
        }

        if (Str(input, "data") is { } data && CodebaseGraphQueries.QuotedValue(data) is { } value && string.IsNullOrWhiteSpace(value))
        {
            return $"data is empty: {Described().First(member => member.Name == "data").Description}";
        }

        if (Strings(input, "symbols").Any(string.IsNullOrWhiteSpace))
        {
            return $"op '{Names[op]}' needs symbols: one or more handles, ids or names, none empty";
        }

        if (input["also"] is not null && (Strings(input, "also") is not { Count: >= 1 } also || also.Any(string.IsNullOrWhiteSpace)))
        {
            return $"op '{Names[op]}' takes also with one or more names, none empty";
        }

        if (op == GraphOp.Outline && input["path"] is not null && input["symbol"] is not null)
        {
            return "op 'outline' takes path or symbol, not both";
        }

        if (op is GraphOp.Body or GraphOp.Uses && Strings(input, "symbols") is not { Count: >= 1 })
        {
            return $"op '{Names[op]}' needs symbols: one or more handles, ids or names";
        }

        return null;
    }

    /// <summary>
    /// The schema of a whole number the tool takes, within <paramref name="bounds"/> - what the
    /// schema a step is given says of it (<see cref="Schema"/>) and what <see cref="Misused"/> holds a person's input to, so
    /// the two doors meet a whole number's type and its bounds in one wording.
    /// </summary>
    /// <param name="bounds">Its least and its most.</param>
    private static JsonObject Bounded((int Least, int Most) bounds) => AgentTools.WholeNumber(null, bounds.Least, bounds.Most);

    /// <summary>The note every answer ends with, of the files whose extract the view the tool answers from now no longer holds, where there are any.</summary>
    private IReadOnlyList<string> UnheldLines() => UnheldLines(Queries);

    /// <summary>The note every answer of <paramref name="view"/> ends with, of the files whose extract it no longer holds, where there are any.</summary>
    private IReadOnlyList<string> UnheldLines(CodebaseGraphQueries view)
    {
        var unheld = view.Unheld;

        if (unheld.Count == 0)
        {
            return [];
        }

        var readable = unheld.Where(MayRead).ToList();
        var named = readable.Count == 0 ? string.Empty : ": " + string.Join(", ", readable.Select(ReportText.Printable));
        var hidden = unheld.Count - readable.Count;
        var unread = hidden == 0 ? string.Empty : $" ({ReportText.Counted(hidden, "file")} of them where your reads do not reach)";
        return [$"{ReportText.Counted(unheld.Count, "file")} whose extract the graph no longer holds, its declarations in no answer{named}{unread}"];
    }

    private static GraphToolAnswer Usage(string text) => new(text, GraphToolOutcome.Usage);

    private static string? Str(JsonObject input, string name)
        => input.TryGetPropertyValue(name, out var value) && value is JsonValue json && json.TryGetValue(out string? text) ? text : null;

    /// <summary>
    /// A member's whole number, read as the schema's <c>integer</c> reads one - <c>2</c>, <c>2.0</c> and <c>2e0</c> alike - by
    /// the one exact reader of a whole number's value (<see cref="Schemas.JsonSchemaSubset.Integer"/>), so the tool reads the
    /// number its schema took, and a person's <c>query-codebase-graph</c>, whose <c>--page</c> and <c>--depth</c> are the JSON
    /// numbers they write, is held to the same reading and the same bounds (<see cref="Misused"/>); null where the input
    /// leaves it out or it is no whole number an int holds - past which the bounds refuse the call first, at either door.
    /// </summary>
    private static int? Int(JsonObject input, string name)
        => input.TryGetPropertyValue(name, out var value) ? Schemas.JsonSchemaSubset.Integer(value) : null;

    private static bool Flag(JsonObject input, string name)
        => input.TryGetPropertyValue(name, out var value) && value is JsonValue json && json.TryGetValue(out bool flag) && flag;

    private static IReadOnlyList<string> Strings(JsonObject input, string name)
        => input.TryGetPropertyValue(name, out var value) && value is JsonArray array
            ? [.. array.OfType<JsonValue>().Select(json => json.TryGetValue(out string? text) ? text : null).OfType<string>()]
            : [];
}

