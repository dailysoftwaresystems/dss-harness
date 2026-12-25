using System.Text.Json.Serialization;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// One line of a step's <c>graph.jsonl</c>, in its directory beside its stored stream: what the step's codebase graph was
/// asked and gave, a line for each, appended whole as it happens. A call of the <c>graph</c> tool, an escape of its
/// narrowing of reads and a whole read it answered with the file's outline are lines; so is the first message of each
/// launch of a step that has a graph - what of the graph that message was given, or why no pack - written as the message
/// is, before any line of the launch's calls.
/// </summary>
/// <remarks>
/// Read back by the options that refuse a member the type does not name and one it needs that the line leaves out
/// (<see cref="FileSystem.JsonStateFile.LineOptions"/>), so a line is exactly what was written or is refused.
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(GraphCallLine), "call")]
[JsonDerivedType(typeof(GraphPromptLine), "prompt")]
[JsonDerivedType(typeof(GraphEscapeLine), "escape")]
[JsonDerivedType(typeof(GraphOutlinedLine), "outlinedRead")]
[JsonDerivedType(typeof(GraphDeniedLine), "deniedRead")]
public abstract record GraphStepLine
{
    /// <summary>Why the line does not read as one, or null where it does.</summary>
    public abstract string? Problem();
}

/// <summary>
/// The first message of one launch of the step, a line of its <c>graph.jsonl</c> written as the message is, before any
/// line of the launch's calls: what of the graph that message was given and what it cost - the map's tokens, the pack's
/// seeds, nodes and tokens and what was left out, or the tokens of the changes a conversation gone on with was told in
/// their place - and why it was given no pack, where it was given none. Every launch writes one - an attempt's first, a
/// retry's, a move to another entry's - so each says what that launch's conversation holds.
/// </summary>
/// <param name="MapTokens">The map's estimated tokens; 0 where none was given.</param>
/// <param name="Seeds">How many nodes the pack was seeded from.</param>
/// <param name="Nodes">How many nodes the pack lists.</param>
/// <param name="Tokens">The pack's estimated tokens.</param>
/// <param name="LeftOut">How many of the pack's lines did not fit its cap: 0 since the pack is paged and page 1 says where the whole is; kept so older graph.jsonl lines read.</param>
/// <param name="Why">
/// Why the launch was given no pack, where it was given none: the sentence for a graph the run never built, or for one
/// whose records do not read, a step that asked for none, a conversation gone on with, a compaction's record; null where
/// it was given one, or the changes in its place.
/// </param>
/// <param name="ChangesTokens">The estimated tokens of the changes of the codebase a conversation gone on with was told in the place of a map and a pack; 0 where it was told none.</param>
public sealed record GraphPromptLine(int MapTokens, int Seeds, int Nodes, int Tokens, int LeftOut, string? Why = null, int ChangesTokens = 0) : GraphStepLine
{
    /// <inheritdoc/>
    public override string? Problem()
        => MapTokens < 0 || Seeds < 0 || Nodes < 0 || Tokens < 0 || LeftOut < 0 || ChangesTokens < 0 ? "a count is never below 0"
            : Why is null && Tokens == 0 && ChangesTokens == 0 && MapTokens == 0 ? "a prompt line names what its launch was given of the graph, or why it was given no pack"
            : Why is not null && (Seeds > 0 || Nodes > 0 || Tokens > 0 || LeftOut > 0 || ChangesTokens > 0) ? "a prompt line that says why no pack was given names no pack and no changes"
            : ChangesTokens > 0 && (MapTokens > 0 || Tokens > 0) ? "a conversation told the changes of the codebase is given no map and no pack"
            : null;
}

/// <summary>
/// One whole read let past the narrowing (<c>graphReads: narrow</c>): the file, its lines and tokens, and the escape that
/// let it - <c>lowConfidence</c>, the graph not sure of the file, with why - or <c>stated</c>, the agent's reason with
/// <c>wholeFile</c>.
/// </summary>
/// <param name="Path">The file, relative to the tree with forward separators.</param>
/// <param name="Lines">How many lines the file holds.</param>
/// <param name="Tokens">The file's estimated tokens.</param>
/// <param name="Escape">The escape: <see cref="LowConfidence"/> or <see cref="Stated"/>.</param>
/// <param name="Why">Why it let the read: the graph's own words where it is not sure, the agent's reason where it stated one.</param>
public sealed record GraphEscapeLine(string Path, int Lines, int Tokens, string Escape, string Why) : GraphStepLine
{
    /// <summary>The escape of a file the graph is not sure of: allowed without a word.</summary>
    public const string LowConfidence = "lowConfidence";

    /// <summary>The escape of a reason the agent gave with <c>graph</c>'s <c>wholeFile</c>.</summary>
    public const string Stated = "stated";

    /// <inheritdoc/>
    public override string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "an escape names the file it let by"
            : Lines < 1 || Tokens < 0 ? "an escape's file holds lines, and its tokens are never below 0"
            : Escape is not (LowConfidence or Stated) ? $"'{Escape}' is not an escape: {LowConfidence} or {Stated}"
            : string.IsNullOrWhiteSpace(Why) ? "an escape says why the read was let by"
            : null;
}

/// <summary>
/// One whole read the narrowing (<c>graphReads: narrow</c>) answered with the file's outline in its place: the file, its
/// lines, what reading it whole would have cost and what the outline given instead cost - the two a step's figures weigh
/// the narrowing by (<c>outlinedReads</c>).
/// </summary>
/// <param name="Path">The file, relative to the tree with forward separators.</param>
/// <param name="Lines">How many lines the file holds.</param>
/// <param name="Tokens">The file's estimated tokens: what the whole read would have cost.</param>
/// <param name="OutlineTokens">The estimated tokens of the answer given in its place - its line and the file's outline.</param>
public sealed record GraphOutlinedLine(string Path, int Lines, int Tokens, int OutlineTokens) : GraphStepLine
{
    /// <inheritdoc/>
    public override string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "an outlined read names the file it outlined"
            : Lines < 1 || Tokens < 0 || OutlineTokens < 1 ? "an outlined read's file holds lines, its tokens are never below 0, and its outline holds some"
            : null;
}

/// <summary>
/// One whole read the narrowing refused, as a build before the narrowing answered such a read with the file's outline
/// wrote it: the file, its lines and its tokens. No line of the kind is written now; one is read, so the
/// <c>graph.jsonl</c> of a step an earlier build began still reads, and counted in no figure - it was neither a read
/// nor an outline given.
/// </summary>
/// <param name="Path">The file, relative to the tree with forward separators.</param>
/// <param name="Lines">How many lines the file holds.</param>
/// <param name="Tokens">The file's estimated tokens.</param>
public sealed record GraphDeniedLine(string Path, int Lines, int Tokens) : GraphStepLine
{
    /// <inheritdoc/>
    public override string? Problem()
        => string.IsNullOrWhiteSpace(Path) ? "a denied read names the file it refused"
            : Lines < 1 || Tokens < 0 ? "a denied read's file holds lines, and its tokens are never below 0"
            : null;
}

/// <summary>
/// One call of the <c>graph</c> tool: its operation, how it ended, the nodes it asked about, served and edited, what the
/// answer cost, and the nodes a <c>pack</c> answer's page listed.
/// </summary>
/// <param name="Op">The operation it asked, as the call named it; empty where a misused call named none.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Asked">The nodes it asked about by name - <c>node</c>, <c>related</c>, <c>body</c> - by id.</param>
/// <param name="Served">The nodes a line of which it gave, by id.</param>
/// <param name="Edited">The node it edited, by the id it had; none where it wrote none.</param>
/// <param name="Wrote">The lines it wrote, where it wrote; null where it wrote none.</param>
/// <param name="Tokens">The answer's estimated tokens - its bytes over four, the one bound every answer is held to.</param>
/// <param name="Hits">How many text hits the answer added where the graph was not sure.</param>
/// <param name="Listed">
/// The nodes the page of the context pack it gave lists, by id, each once (<see cref="GraphToolFacts.Listed"/>): no use
/// of any, which the working set never counts, and what the step's figures weigh the pages it pulled by
/// (<c>pulled.pack.used</c>); null for every other call, and on a line an earlier build wrote, which still reads.
/// </param>
public sealed record GraphCallLine(string Op, GraphToolOutcome Outcome, IReadOnlyList<string> Asked, IReadOnlyList<string> Served, IReadOnlyList<string> Edited, GraphWrittenLines? Wrote = null, int Tokens = 0, int Hits = 0, IReadOnlyList<string>? Listed = null) : GraphStepLine
{
    /// <summary>The line of the call <paramref name="op"/> named, answered by <paramref name="answer"/>.</summary>
    /// <param name="op">The operation the call named; null where it named none.</param>
    /// <param name="answer">What the tool answered.</param>
    public static GraphCallLine Of(string? op, GraphToolAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return new GraphCallLine(op ?? string.Empty, answer.Outcome, answer.Facts.Asked, answer.Facts.Served, answer.Facts.Edited, answer.Facts.Wrote, Codebase.EstimatedTokens.Of(answer.Text), answer.Facts.Hits, answer.Facts.Listed is { Count: > 0 } listed ? listed : null);
    }

    /// <inheritdoc/>
    public override string? Problem()
        => string.IsNullOrWhiteSpace(Op) && Outcome != GraphToolOutcome.Usage ? "a call names its operation, unless it was refused as misused"
            : !Enum.IsDefined(Outcome) ? $"'{Outcome}' is no way a call ends"
            : Asked.Concat(Served).Concat(Edited).Concat(Listed ?? []).Any(string.IsNullOrWhiteSpace) ? "a node is named by its id"
            : Tokens < 0 || Hits < 0 ? "a call's tokens and hits are never below 0"
            : (Outcome == GraphToolOutcome.Wrote) != (Edited.Count == 1) || Edited.Count > 1 || (Outcome == GraphToolOutcome.Wrote) != (Wrote is not null)
                ? "a call that wrote edited one node and names the lines it wrote, and one that wrote nothing neither"
            : Wrote?.Problem();
}
