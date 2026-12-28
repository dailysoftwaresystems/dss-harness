using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>How a step used a node, as its working set says it.</summary>
public static class WorkingSetUses
{
    /// <summary>A write met the node's own lines - the <c>graph</c> tool's <c>edit</c>, <c>Edit</c>, <c>Write</c>, <c>replace_in_file</c>, <c>insert_in_file</c>, <c>create_file</c> - or an <c>edit</c> named it.</summary>
    public const string Edited = "edited";

    /// <summary>The <c>graph</c> tool's <c>body</c> served its lines.</summary>
    public const string Served = "served";

    /// <summary>A read met its own lines: <c>Read</c>, <c>view_file</c>.</summary>
    public const string Read = "read";

    /// <summary>The <c>graph</c> tool was asked about it by name: <c>node</c>, <c>related</c>, <c>body</c>.</summary>
    public const string Found = "found";

    /// <summary>Every use, in the order a node's uses are written.</summary>
    public static IReadOnlyList<string> All { get; } = [Edited, Served, Read, Found];
}

/// <summary>One node a step touched: its id, how it used it and how often, and - where the view still holds it at the step's end - its handle, file, lines and hash then.</summary>
/// <param name="Id">The node's id.</param>
/// <param name="Uses">How the step used it, each once, in <see cref="WorkingSetUses.All"/>' order.</param>
/// <param name="Times">How often it was touched: once for each of its uses in each call that touched it.</param>
/// <param name="Handle">Its handle at the step's end; null where the view no longer holds it.</param>
/// <param name="Path">The file it was touched in, or declared in, at the step's end; null where the view no longer holds it.</param>
/// <param name="Start">Its first line there; null where the view no longer holds it.</param>
/// <param name="End">Its last line there, inclusive; null where the view no longer holds it.</param>
/// <param name="Hash">Its hash there - the first <see cref="CodeGraphIds.HashLength"/> characters of its digest (<see cref="CodeGraphIds.HashOf"/>); null for a node with none, and where the view no longer holds it.</param>
/// <param name="Gone">Whether the view no longer holds it at the step's end: kept by its id alone.</param>
public sealed record WorkingSetNode(
    string Id,
    IReadOnlyList<string> Uses,
    int Times,
    string? Handle = null,
    string? Path = null,
    int? Start = null,
    int? End = null,
    string? Hash = null,
    bool Gone = false)
{
    /// <summary>Whether a write met it: a seed above the rest.</summary>
    [JsonIgnore]
    public bool Edited => Uses.Contains(WorkingSetUses.Edited, StringComparer.Ordinal);

    /// <summary>Why the node does not read as one, or null where it does.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) ? "a node is named by its id"
            : Uses.Count == 0 || !Uses.SequenceEqual(WorkingSetUses.All.Where(Uses.Contains), StringComparer.Ordinal)
                ? $"'{Id}' is used as each of {string.Join(", ", WorkingSetUses.All)} once at most, in that order, and as one at least"
            : Times < Uses.Count ? $"'{Id}' is touched at least once for each of its uses"
            : Gone && (Handle ?? Path ?? Hash) is not null || Gone && (Start ?? End) is not null ? $"'{Id}' is gone, and kept by its id alone"
            : !Gone && (string.IsNullOrWhiteSpace(Handle) || string.IsNullOrWhiteSpace(Path) || Start is not >= 1 || End < Start || End is null)
                ? $"'{Id}' is held, and named by its handle, its file and its lines"
            : null;
}

/// <summary>
/// What a step found and used (value 372): each node it edited, served, read and found, to be written by the engine when
/// the step ends as <c>working-set.json</c> beside its output - never by the model - and read as
/// seeds by the context packs of the steps after it (<see cref="ContextPackRequest.Worked"/>).
/// </summary>
/// <remarks>
/// It is made from the step's <c>graph.jsonl</c> (<see cref="GraphCallLine"/>) and the tool calls its stored stream holds,
/// on every client's form of them, each read and write matched to the nodes the view holds at the step's end whose own
/// lines it meets (<see cref="CodeOwnLines"/>): a read by where the lines its answer gave stand once in the file as the
/// step left it, else by their numbers; a write by where its new text stands there once - every place, where it replaced
/// every occurrence - else by the lines its call names; a whole file's write by every line. Text is found there line by
/// line, each line's trailing blanks aside, as a client may strip them as it writes.
/// </remarks>
/// <param name="Nodes">Every node the step touched, however many: edited first, then by how often each was touched, then by when first - the graph's calls before the stream's.</param>
/// <param name="LeftOut">
/// How many more an earlier build of this tool left out of a working set it kept, when it kept at most 200 - read as it
/// was written, so an old record says what it lacks; a working set made now leaves none out, and says 0.
/// </param>
/// <param name="Unplaced">
/// How many writes were matched to no node: a deletion, which writes no lines, new text found nowhere it may stand -
/// once, or at least once where it replaced every occurrence - by a call that names no lines, and a whole file's write
/// whose file does not read as the step left it.
/// </param>
public sealed partial record CodebaseWorkingSet(IReadOnlyList<WorkingSetNode> Nodes, int LeftOut = 0, int Unplaced = 0)
{
    /// <summary>Why the record does not read as one, or null where it does.</summary>
    public string? Problem()
    {
        if (LeftOut < 0 || Unplaced < 0)
        {
            return "a count is never below 0";
        }

        if (Nodes.Select(node => node.Problem()).FirstOrDefault(problem => problem is not null) is { } problem)
        {
            return problem;
        }

        return Nodes.GroupBy(node => node.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice
            ? $"'{twice.Key}' is in the working set twice"
            : null;
    }

    /// <summary>
    /// How many of <paramref name="listed"/> the step then used: its nodes the view still held at its end that are among
    /// them, each once - the one rule a pack's use is counted by, the page 1 its first message was pushed
    /// (<c>pack.used</c>) and the pages the graph tool's <c>pack</c> gave it (<c>pulled.pack.used</c>) alike. A node a page
    /// listed is no use of it: only a touch the working set counts is.
    /// </summary>
    /// <param name="listed">The nodes a pack listed, by id, in any order and any number of times.</param>
    public int Used(IEnumerable<string> listed)
    {
        ArgumentNullException.ThrowIfNull(listed);

        var among = listed.ToHashSet(StringComparer.Ordinal);
        return Nodes.Count(node => !node.Gone && among.Contains(node.Id));
    }

    /// <summary>
    /// The working set of a step that has ended: the nodes its <c>graph</c> calls asked about, served and edited, and those
    /// whose own lines its reads and writes met, as <paramref name="view"/> - its view at the step's end - holds them; a
    /// node a <c>pack</c> answer listed (<see cref="GraphCallLine.Listed"/>) is none of them, for listing it is no use.
    /// </summary>
    /// <param name="view">The step's view, synced at its end.</param>
    /// <param name="stream">The step's stored stream (<see cref="Orchestration.OrchestrationStore.ReadStepStream"/>), every attempt's.</param>
    /// <param name="graph">The step's <c>graph.jsonl</c>, in order.</param>
    /// <param name="fileSystem">Reads the files the step wrote, as it left them.</param>
    /// <param name="pathComparison">How the platform compares paths: a call's path under the tree is told by it.</param>
    public static CodebaseWorkingSet Make(
        CodebaseGraphQueries view,
        IReadOnlyList<AgentEvent> stream,
        IReadOnlyList<GraphStepLine> graph,
        IFileSystem fileSystem,
        StringComparison pathComparison)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(fileSystem);

        return new Making(view, fileSystem, pathComparison).Make(stream, graph);
    }

    /// <summary>
    /// The whole-file reads <paramref name="stream"/> holds, on every client's form of them as the working set reads its
    /// calls - Claude Code's <c>Read</c> with neither an offset nor a limit, the runtime's <c>view_file</c> with neither a
    /// page nor a start nor an end line, whose answer gave the file's lines, numbered as a read gives them - how many, and
    /// the estimated tokens of what they gave. A page of a file is no whole read, and a whole read the narrowing answered
    /// with the file's outline gave none of its lines: the step's figures count that apart (<c>outlinedReads</c>).
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's.</param>
    public static (int Count, int Tokens) WholeFileReads(IReadOnlyList<AgentEvent> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var count = 0;
        var tokens = 0;

        foreach (var call in AgentStreamCalls.Of(stream))
        {
            if (call.Tool is ClaudeCodeTools.Read or AgentTools.ViewFile
                && call.Input["offset"] is null && call.Input["limit"] is null && call.Input["page"] is null && call.Input["start_line"] is null && call.Input["end_line"] is null
                && NumberedLine().IsMatch(call.Result))
            {
                count++;
                tokens += EstimatedTokens.Of(call.Result);
            }
        }

        return (count, tokens);
    }

    /// <summary>
    /// The seeds <paramref name="sets"/> give a step's pack, in the order they are given: each node the view held once -
    /// every one of every set, however many - edited where any set says so, used as often as every set together says it
    /// was touched; a node gone is no seed.
    /// </summary>
    /// <param name="sets">The working sets the step is given: of the step it goes on with, of each it depends on directly, of its own earlier visits.</param>
    public static IReadOnlyList<ContextPackWorked> Seeds(IEnumerable<CodebaseWorkingSet> sets) => Seeds(sets, []);

    /// <summary>
    /// The seeds <paramref name="sets"/> give, then those <paramref name="after"/> - seeds the sets that come after them
    /// gave already (<see cref="Seeds(IEnumerable{CodebaseWorkingSet})"/>) - joined by the same rule: what the sets and the
    /// ones <paramref name="after"/> was made of give together, in their order, whichever were read before. So the seeds of a
    /// step's earlier visits are made once as its work goes on, each visit's set put before them as it ends, never read
    /// again for each visit after.
    /// </summary>
    /// <param name="sets">The working sets, in their order.</param>
    /// <param name="after">The seeds of the sets that come after them, in their order.</param>
    public static IReadOnlyList<ContextPackWorked> Seeds(IEnumerable<CodebaseWorkingSet> sets, IEnumerable<ContextPackWorked> after)
    {
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(after);

        var seeds = new List<ContextPackWorked>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);

        // A set's node is one touch of it, counted at least once; a seed made already holds its count of every touch.
        var touches = sets.SelectMany(set => set.Nodes).Where(node => !node.Gone).Select(node => new ContextPackWorked(node.Id, node.Edited) { Uses = Math.Max(1, node.Times) });

        foreach (var touch in Work.Each(touches.Concat(after)))
        {
            if (!at.TryGetValue(touch.Id, out var index))
            {
                at[touch.Id] = seeds.Count;
                seeds.Add(touch);
                continue;
            }

            seeds[index] = seeds[index] with { Edited = seeds[index].Edited || touch.Edited, Uses = seeds[index].Uses + touch.Uses };
        }

        return seeds;
    }

    /// <summary>The hash of each of <paramref name="lines"/> alone (<see cref="CodeGraphIds.LineHashOf"/>), in their order: each line hashed once, a step each.</summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    internal static IReadOnlyList<string> LineHashesOf(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var hashes = new string[lines.Count];

        for (var line = 1; line <= lines.Count; line++)
        {
            Work.Step();
            hashes[line - 1] = CodeGraphIds.LineHashOf(lines, line);
        }

        return hashes;
    }

    /// <summary>
    /// The lines <paramref name="text"/> stands on in <paramref name="lines"/>, each line's trailing blanks aside: the one place
    /// it stands, or each place where <paramref name="every"/>; none where it stands in more than one and one was asked.
    /// Each place's line is counted from the place before it, so the file is gone through once however many places it holds.
    /// </summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="text">The text, which holds more than blanks.</param>
    /// <param name="every">Whether each place is asked, and not the one.</param>
    internal static List<(int First, int Last)> PlacesOf(IReadOnlyList<string> lines, string text, bool every)
    {
        var sought = Trimmed(CodeFileText.Lines(text.TrimEnd('\r', '\n')));
        var whole = Trimmed(lines);
        var places = new List<(int First, int Last)>();

        // A line feed it opens or closes with - a blank line, or one of blanks - says where it stands, and is no line it wrote.
        var lead = sought.Length - sought.TrimStart('\n').Length;
        var spans = sought.AsSpan().Trim('\n').Count('\n');
        var (line, counted) = (1, 0);

        // A second place answers what asks for the one: no place after it is looked for.
        for (var at = whole.IndexOf(sought, StringComparison.Ordinal); at >= 0 && (every || places.Count < 2); at = whole.IndexOf(sought, at + sought.Length, StringComparison.Ordinal))
        {
            var between = whole.AsSpan(counted, at - counted);
            Work.Steps(between.Length);
            line += between.Count('\n');
            counted = at;
            places.Add((line + lead, line + lead + spans));
        }

        return every || places.Count == 1 ? places : [];

        // Joined by line feeds, each without its trailing spaces and tabs.
        static string Trimmed(IEnumerable<string> lines) => string.Join('\n', lines.Select(line => line.TrimEnd(' ', '\t')));
    }

    /// <summary>
    /// Where the lines an edit wrote (<paramref name="wrote"/>) stand once in <paramref name="lines"/>, whose lines' hashes are
    /// <paramref name="hashes"/> (<see cref="LineHashesOf"/>): their lines' hashes found in the file's by one match of
    /// Knuth, Morris and Pratt - the file's hashes and the written ones each met a bounded number of times, so the work is
    /// linear in the file and in the lines, never their product - that stops at a second place, and the one place found
    /// then told by the hash of the lines together. Null where they stand nowhere, or in more than one place, or their hash
    /// tells them nowhere they stand, or an earlier build named them by no line's hash.
    /// </summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="hashes">The hash of each of the file's lines, in their order.</param>
    /// <param name="wrote">The lines an edit wrote.</param>
    internal static (int First, int Last)? WrittenAt(IReadOnlyList<string> lines, IReadOnlyList<string> hashes, GraphWrittenLines wrote)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(hashes);
        ArgumentNullException.ThrowIfNull(wrote);

        if (wrote is not { Hash: { } hash, LineHashes: { } written, Count: > 0 and var count } || written.Length != (long)count * CodeGraphIds.HashLength)
        {
            return null;
        }

        var length = CodeGraphIds.HashLength;
        ReadOnlySpan<char> Of(int at) => written.AsSpan(at * length, length);

        // How far each start of the written hashes is also an end of them: the match's table, made in steps linear in them.
        var back = new int[count];

        for (int at = 1, matched = 0; at < count; at++)
        {
            while (matched > 0 && !Of(at).SequenceEqual(Of(matched)))
            {
                Work.Step();
                matched = back[matched - 1];
            }

            Work.Step();
            matched += Of(at).SequenceEqual(Of(matched)) ? 1 : 0;
            back[at] = matched;
        }

        List<int> starts = [];

        for (int at = 0, matched = 0; at < hashes.Count && starts.Count < 2; at++)
        {
            while (matched > 0 && !Of(matched).SequenceEqual(hashes[at]))
            {
                Work.Step();
                matched = back[matched - 1];
            }

            Work.Step();
            matched += Of(matched).SequenceEqual(hashes[at]) ? 1 : 0;

            if (matched == count)
            {
                starts.Add(at - count + 2);
                matched = back[matched - 1];
            }
        }

        return starts is [var start] && CodeGraphIds.HashOf(CodeGraphIds.Digest(lines, start, start + count - 1)) == hash
            ? (start, start + count - 1)
            : null;
    }

    /// <summary>The making of one working set: each touch of a node counted, in the order first touched.</summary>
    private sealed class Making(CodebaseGraphQueries view, IFileSystem fileSystem, StringComparison pathComparison)
    {
        private readonly Dictionary<string, Touch> _touched = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<string>?> _lines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<string>> _lineHashes = new(StringComparer.Ordinal);
        private int _unplaced;

        public CodebaseWorkingSet Make(IReadOnlyList<AgentEvent> stream, IReadOnlyList<GraphStepLine> graph)
        {
            foreach (var call in graph.OfType<GraphCallLine>())
            {
                // The lines an edit wrote - where their hash stands once now, else where it wrote them - matched as every write's
                // are; the node it named, where they declare it no longer.
                var met = call.Wrote is { Count: > 0 } wrote && view.HeldPath(wrote.Path) is { } written
                    ? Met(written, [Hashed(written, wrote) ?? (wrote.Start, wrote.Start + wrote.Count - 1)], WorkingSetUses.Edited)
                    : [];

                Touched([.. call.Edited.Except(met, StringComparer.Ordinal)], WorkingSetUses.Edited);
                Touched(call.Served, WorkingSetUses.Served);
                Touched(call.Asked, WorkingSetUses.Found);
            }

            foreach (var call in AgentStreamCalls.Of(stream))
            {
                Call(call.Tool, call.Input, call.Result);
            }

            List<WorkingSetNode> nodes = [.. _touched.Values
                .OrderByDescending(touch => touch.Uses.Contains(WorkingSetUses.Edited))
                .ThenByDescending(touch => touch.Times)
                .ThenBy(touch => touch.Order)
                .Select(Node)];

            return new CodebaseWorkingSet(nodes, LeftOut: 0, _unplaced);
        }

        /// <summary>
        /// One call of a client's file tools, by the tool the one reading of a stream's calls names
        /// (<see cref="AgentStreamCalls"/>) - a call Claude Code made of the engine's tool server as the runtime's tool it is:
        /// a read by the lines its answer gave, a write by the lines it wrote.
        /// </summary>
        private void Call(string tool, JsonObject input, string result)
        {
            switch (tool)
            {
                case ClaudeCodeTools.Read or AgentTools.ViewFile:
                    if (Held(input, tool) is { } read && Numbered(result) is { } given)
                    {
                        // Where the lines it gave stand once now - a later write may have moved them - else where their numbers say.
                        Met(read, [given.Text is { } text && Located(read, text, every: false) is [var once] ? once : (given.First, given.Last)], WorkingSetUses.Read);
                    }

                    break;

                case ClaudeCodeTools.Edit or AgentTools.ReplaceInFile:
                    Wrote(input, tool, Text(input, "new_string"), Flag(input, "replace_all"), named: null);
                    break;

                case AgentTools.InsertInFile:
                    Wrote(input, tool, Text(input, "text"), every: false, Number(input, "line") is { } line && Text(input, "text") is { } inserted
                        ? (line, line + Math.Max(1, CodeFileText.Lines(inserted).Count) - 1)
                        : null);
                    break;

                case ClaudeCodeTools.Write or AgentTools.CreateFile:
                    if (Held(input, tool) is not { } whole)
                    {
                        break;
                    }

                    // A whole file's write meets every line of the file as the step left it; one that does not read now - gone
                    // since, or no text - meets no line it can be placed by.
                    if (LinesOf(whole) is { } all)
                    {
                        Met(whole, [(1, all.Count)], WorkingSetUses.Edited);
                    }
                    else
                    {
                        _unplaced++;
                    }

                    break;
            }
        }

        /// <summary>
        /// A write of <paramref name="text"/>: where it stands once in the file as the step left it - each place it stands,
        /// where it replaced <paramref name="every"/> occurrence - else the lines its call <paramref name="named"/>, else
        /// matched to none and counted.
        /// </summary>
        private void Wrote(JsonObject input, string tool, string? text, bool every, (int First, int Last)? named)
        {
            if (Held(input, tool) is not { } path)
            {
                return;
            }

            var placed = Located(path, text, every);

            if (placed.Count == 0 && named is { } lines)
            {
                placed = [lines];
            }

            if (placed.Count == 0)
            {
                _unplaced++;
            }

            Met(path, placed, WorkingSetUses.Edited);
        }

        /// <summary>
        /// The lines <paramref name="text"/> stands on in the file at <paramref name="path"/> as the step left it, each
        /// line's trailing blanks aside: the one place it stands, or each place where <paramref name="every"/> - none where it
        /// holds nothing but blanks, or stands nowhere it may.
        /// </summary>
        private List<(int First, int Last)> Located(string path, string? text, bool every)
        {
            if (string.IsNullOrWhiteSpace(text) || LinesOf(path) is not { } lines)
            {
                return [];
            }

            return PlacesOf(lines, text, every);
        }

        /// <summary>
        /// Where the lines an edit wrote stand once in the file as the step left it (<see cref="WrittenAt"/>), each of the
        /// file's lines hashed once however many edits wrote in it; null where they stand nowhere once, or nothing names them.
        /// </summary>
        private (int First, int Last)? Hashed(string path, GraphWrittenLines wrote)
        {
            if (LinesOf(path) is not { } lines)
            {
                return null;
            }

            if (!_lineHashes.TryGetValue(path, out var hashes))
            {
                _lineHashes[path] = hashes = LineHashesOf(lines);
            }

            return WrittenAt(lines, hashes, wrote);
        }

        /// <summary>
        /// Each declaration of the file at <paramref name="path"/> whose own lines one of <paramref name="places"/> meets,
        /// touched once as <paramref name="use"/>: their ids. What is inside what is the one rule a change is told by
        /// (<see cref="CodeHeldLines"/>), made once for the file, so a declaration costs those inside its holder once and
        /// never the file's each - a declaration a counted step.
        /// </summary>
        private List<string> Met(string path, IReadOnlyList<(int First, int Last)> places, string use)
        {
            if (places.Count == 0)
            {
                return [];
            }

            // Each card's declaration in this file, by the one rule of what is inside what.
            List<(string Id, ExtractNode Node)> declared = [.. (view.OutlineFile(path) ?? [])
                .Where(card => CodeNodeKinds.Declarations.Contains(card.Kind, StringComparer.Ordinal))
                .Select(card => (card.Id, Node: view.PartsOf(card.Id).FirstOrDefault(part => part.Path == path)?.Node))
                .Where(one => one.Node is not null)
                .Select(one => (one.Id, one.Node!))];
            var own = new CodeHeldLines([.. declared.Select(one => one.Node)]);
            var met = new List<string>();

            foreach (var (id, node) in declared)
            {
                Work.Step();

                if (places.Any(place => own.Of(node).Meet(place.First, place.Last, node.Start, node.End)))
                {
                    Touched([id], use, path);
                    met.Add(id);
                }
            }

            return met;
        }

        private void Touched(IReadOnlyList<string> ids, string use, string? path = null)
        {
            foreach (var id in ids)
            {
                if (!_touched.TryGetValue(id, out var touch))
                {
                    touch = _touched[id] = new Touch(id, _touched.Count);
                }

                // The first file a read or a write met it in names it: a graph call names no file.
                touch.Path ??= path;
                touch.Uses.Add(use);
                touch.Times++;
            }
        }

        private WorkingSetNode Node(Touch touch)
        {
            List<string> uses = [.. WorkingSetUses.All.Where(touch.Uses.Contains)];

            if (!view.Holds(touch.Id))
            {
                return new WorkingSetNode(touch.Id, uses, touch.Times, Gone: true);
            }

            var card = (touch.Path is { } path ? view.Part(touch.Id, path) : null) ?? view.Card(touch.Id);
            return new WorkingSetNode(touch.Id, uses, touch.Times, card.Handle, card.Path, card.Start, card.End, card.Hash);
        }

        /// <summary>
        /// The file the view holds that a call's path names - Claude Code's <c>file_path</c>, the runtime's <c>path</c>, relative
        /// to the tree or under it - by the one rule a file is matched to a view (<see cref="CodebaseGraphQueries.PathOf"/>): the
        /// view is of the tree the step read, so a path of another tree - the main checkout's, read by a reader beside its own -
        /// names none.
        /// </summary>
        private string? Held(JsonObject input, string tool)
        {
            if (Text(input, ClaudeCodeTools.Find(tool)?.Tool.Subject ?? "path") is not { } written
                || string.IsNullOrWhiteSpace(written))
            {
                return null;
            }

            string? relative;

            try
            {
                relative = view.PathOf(Path.Combine(view.Tree, written), pathComparison);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }

            return relative is null ? null : view.HeldPath(relative);
        }

        /// <summary>The lines of the file at <paramref name="path"/> as the step left it, as an extract numbers them; null where it is gone or does not read.</summary>
        private IReadOnlyList<string>? LinesOf(string path)
        {
            if (!_lines.TryGetValue(path, out var lines))
            {
                try
                {
                    using var decoded = CodeFileText.Decode(fileSystem.ReadAllBytes(Path.Combine(view.Tree, path.Replace('/', Path.DirectorySeparatorChar))), CharacterSet.Asked(view.Files.GetValueOrDefault(path)?.Charset));
                    lines = decoded.IsRead ? [.. decoded.Text.Lines] : null;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    lines = null;
                }

                _lines[path] = lines;
            }

            return lines;
        }

        private static string? Text(JsonObject input, string name) => input[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        /// <summary>
        /// A line a call names, 1 or more, read as the tool that ran it read it - <c>7</c>, <c>7.0</c> and <c>7e0</c> alike -
        /// through the one exact reader of a whole number's value (<see cref="Schemas.JsonSchemaSubset.Integer"/>); null where
        /// the call names none, or none an int holds, which no file's line reaches.
        /// </summary>
        private static int? Number(JsonObject input, string name) => Schemas.JsonSchemaSubset.Integer(input[name]) is >= 1 and int number ? number : null;

        private static bool Flag(JsonObject input, string name) => input[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

        /// <summary>
        /// The first and last line a read's answer numbered - <c>12\t</c> as <c>view_file</c> and Claude Code number them, or
        /// <c>12→</c> - and, where they follow one another, the text of those lines; null where it numbered none.
        /// </summary>
        private static (int First, int Last, string? Text)? Numbered(string result)
        {
            var numbered = NumberedLine().Matches(result)
                .Select(match => (Ok: int.TryParse(match.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line >= 1, Line: line, Text: match.Groups["text"].Value.TrimEnd('\r')))
                .Where(one => one.Ok)
                .ToList();

            if (numbered.Count == 0)
            {
                return null;
            }

            var following = numbered.Select((one, at) => one.Line == numbered[0].Line + at).All(same => same);
            return (numbered[0].Line, Math.Max(numbered[0].Line, numbered.Max(one => one.Line)), following ? string.Join('\n', numbered.Select(one => one.Text)) : null);
        }
    }

    /// <summary>One node a step touched, as it is counted: how, how often, when first, and the first file a read or a write met it in.</summary>
    private sealed class Touch(string id, int order)
    {
        public string Id { get; } = id;

        public int Order { get; } = order;

        public string? Path { get; set; }

        public HashSet<string> Uses { get; } = new(StringComparer.Ordinal);

        public int Times { get; set; }
    }

    /// <summary>A numbered line of a read's answer, as a client numbers it: matched by the one linear engine.</summary>
    private static Regex NumberedLine() => Numbered.Value;

    private static readonly Lazy<Regex> Numbered = new(() => Text.LinearRegex.Compile(@"^[ \t]*(?<line>\d+)(?:\t|→)(?<text>[^\n]*)", RegexOptions.Multiline));
}
