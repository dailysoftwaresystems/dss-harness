using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents.Runtime;

public sealed partial class CodebaseGraphTool
{
    /// <summary>The node <paramref name="card"/> names as an answer lists it: its name after its type's, its lines, and <paramref name="how"/> it is reached; a file by its path alone.</summary>
    private static GraphListed Place(CodebaseGraphQueries on, GraphCard card, string how = "")
        => card.Kind == CodeNodeKinds.File ? new(card.Path, (null, string.Empty), 0, how) : new(card.Path, Called(on, card), card.Path.Length == 0 ? 0 : card.Start, how, card.End);

    /// <summary>What a list names <paramref name="card"/>'s node by: its own name, or, of a lambda, which has none, the member it stands in.</summary>
    private static (string? Type, string Name) Called(CodebaseGraphQueries on, GraphCard card)
        => on.TypeAndName(card.Name.StartsWith('<') ? on.Outermost(card) : card);

    private static string Number(long number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <c>uses</c>: every use of what <c>symbols</c> name - declarations, each with what it holds and what stands for it (<see cref="CodebaseGraphQueries.UsesOf"/>), those outside the
    /// repository, and quoted texts - in one list by file, narrowed to <c>path</c>. Then, a line each, what no binding tells: lines that write a name in a comment or a text, code that writes it bound to nothing or to another
    /// declaration, a name nothing declares, and why the answer may be partial. The files are searched for that by the names alone, once for all of them.
    /// </summary>
    private async Task<GraphToolAnswer> UsesAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var symbols = SymbolsOf(Queries, input);
        var also = SymbolsOf(Queries, input, "also");
        var path = Str(input, "path");
        var ask = new JsonObject { ["symbols"] = new JsonArray([.. symbols.Select(symbol => (JsonNode)symbol)]), ["path"] = path };

        if (also.Count > 0)
        {
            ask["also"] = new JsonArray([.. also.Select(symbol => (JsonNode)symbol)]);
        }

        return await PagedAsync(input, Queries, GraphOp.Uses, ask, $"uses {ReportText.Printable(string.Join(" and ", also.Prepend(string.Join(", ", symbols))))}", async (on, token) =>
        {
            if (Narrow(on, path) is not { } within)
            {
                return new GraphAnswer([NoFileAt(path!)], [], [], [], []);
            }

            if (also.Count > 0)
            {
                return await TogetherAsync(on, [symbols, .. also.Select(symbol => new[] { symbol })], within.Files is null ? null : within.Holds, token).ConfigureAwait(false);
            }

            var said = await UsesSaidAsync(on, symbols, within.Files is null ? null : within.Holds, token).ConfigureAwait(false);
            return new GraphAnswer(said.Head, said.Places.Count == 0 ? [] : [Section(null, said.Places, int.MaxValue)], said.Notes, said.Nodes, []).Partly(said.NotBound, 1);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What <c>uses</c> answers of <paramref name="symbols"/> on the view the tool holds now, waiting for no sync, of the files <paramref name="holds"/> takes.</summary>
    /// <param name="symbols">The names, as an agent writes them.</param>
    /// <param name="holds">Whether a file, by its path in the tree, is one asked of; null for every one.</param>
    /// <param name="cancellationToken">Stops the search of the files' text.</param>
    internal Task<GraphUsesSaid> UsesSaidAsync(IReadOnlyList<string> symbols, Func<string, bool>? holds, CancellationToken cancellationToken) => UsesSaidAsync(Queries, symbols, holds, cancellationToken);

    private async Task<GraphUsesSaid> UsesSaidAsync(CodebaseGraphQueries on, IReadOnlyList<string> symbols, Func<string, bool>? holds, CancellationToken cancellationToken)
    {
        var asked = symbols.Select(symbol => AskedName.Of(on, symbol)).ToList();
        var declared = asked.SelectMany(one => one.Declared).DistinctBy(card => card.Id).ToList();
        var single = asked is [{ Declared.Count: 1 }] ? declared[0].Id : null;
        var held = single is null ? [] : on.HeldBy(single).ToHashSet(StringComparer.Ordinal);
        var uses = on.UsesOf(declared.Select(card => card.Id)).Where(use => Held(use.Path)).ToList();
        var left = uses.Where(use => !MayRead(use.Path)).DistinctBy(use => use.Holder.Id).Count();
        uses.RemoveAll(use => !MayRead(use.Path));

        var places = uses.Select(use => new GraphListed(use.Path, on.TypeAndName(use.Holder), use.Line, use.How) { Of = Of(use), Within = Span(use.Holder) }).ToList();
        var outside = asked.SelectMany(one => one.Outside).Distinct(StringComparer.Ordinal).ToList();

        foreach (var reference in outside.SelectMany(name => on.ReferencesToOutside(name, GraphRelations.Naming).Select(reference => (Name: name, Reference: reference))).Where(one => Held(one.Reference.Path) && MayRead(one.Reference.Path)))
        {
            places.Add(new(reference.Reference.Path, on.TypeAndName(on.Outermost(reference.Reference.Holder)), reference.Reference.Line, asked.Count == 1 && outside.Count == 1 ? string.Empty : ReportText.Printable(reference.Name)) { Within = Span(on.Outermost(reference.Reference.Holder)) });
        }

        // What the files write of the names, read once: a line of code no use was given on, one of a comment or a text, and each line that holds a text asked for or a name nothing declares.
        var words = new GraphWords(asked.SelectMany(one => one.Sought));
        var alone = new long[asked.Count];
        var given = places.Select(place => (place.Path, place.Line)).ToHashSet();
        var hits = new List<(int At, string Path, int Line)>();
        var search = await TextSearchAsync(
            on,
            _ => line => WritingIn(asked, words, line).Count > 0,
            take: holds,
            hit =>
            {
                foreach (var (at, whole) in WritingIn(asked, words, hit.Text))
                {
                    if (!whole)
                    {
                        alone[at]++;
                        continue;
                    }

                    hits.Add((at, on.HeldPath(hit.Path) ?? hit.Path, (int)hit.Line));
                }
            },
            read: null,
            cancellationToken).ConfigureAwait(false);

        foreach (var (at, file, line) in hits.Where(hit => asked[hit.At] is { Declared.Count: 0, Outside.Count: 0 }))
        {
            var holder = on.IdAtLine(file, line) is { } id && on.Part(id, file) is { } card ? on.Outermost(card) : null;
            places.Add(new(file, holder is null ? (null, string.Empty) : on.TypeAndName(holder), line, asked.Count == 1 ? string.Empty : ReportText.Printable(asked[at].Symbol)) { Hit = true, Within = holder is null ? default : Span(holder) });
        }

        var count = places.Select(place => (place.Path, place.Line)).Distinct().Count();

        // Where each is declared: in its file's block where the answer gives that file, else in the head.
        var files = places.Select(place => place.Path).ToHashSet(StringComparer.Ordinal);
        var parts = declared.SelectMany(card => on.PartsOf(card.Id).Select(part => (Card: card, part.Path, part.Node.Start, part.Node.End))).Where(part => MayRead(part.Path)).ToList();
        places.AddRange(parts.Where(part => files.Contains(part.Path)).Select(part => new GraphListed(part.Path, on.TypeAndName(part.Card), part.Start, GraphLines.Declared, part.End)));
        var elsewhere = parts.Where(part => !files.Contains(part.Path)).ToList();

        var heads = parts.Select(part => (part.Path, part.Start)).ToHashSet();
        var rest = hits.Where(hit => asked[hit.At] is { Declared.Count: > 0 } or { Outside.Count: > 0 } && !given.Contains((hit.Path, hit.Line)))
            .Select(hit => (hit.Path, hit.Line)).Distinct()
            .Where(hit => !heads.Contains((hit.Path, hit.Line))).ToList();
        var written = on.WrittenAmong(asked.Where(one => one.Quoted is null).Select(one => one.Word), rest);
        var unbound = on.UnboundNaming(asked.Select(one => one.Word).Distinct(StringComparer.Ordinal));
        var open = rest.Where(hit => written.Contains(hit) && (!on.IsBound(hit.Path) && (unbound.Contains(hit.Path) || !on.Parsed(hit.Path))) && !Declares(hit.Path, hit.Line)).ToList();
        var notes = new List<string>();

        if (open.Count > 0)
        {
            notes.Add($"code bound to nothing writes the name, so any may be a use: {Placed(open)}");
        }

        if (written.Count > open.Count)
        {
            notes.Add($"{ReportText.Counted(written.Count - open.Count, "line")} name another declaration so called: {Placed(rest.Where(hit => written.Contains(hit) && !open.Contains(hit)), counted: true)}");
        }

        if (rest.Count > written.Count)
        {
            notes.Add($"{ReportText.Counted(rest.Count - written.Count, "line")} hold the name in a comment or a text: {Placed(rest.Where(hit => !written.Contains(hit)), counted: true)}");
        }

        notes.AddRange(Alone(asked, alone));
        var moved = files.Where(_since.Written.ContainsKey).Order(StringComparer.Ordinal).ToList();

        if (moved.Count > 0)
        {
            notes.Add(Moved(moved));
        }

        notes.AddRange(Notes(left));
        notes.AddRange((search with { Passed = 0 }).LeftOut(ReportText.Printable));

        if (search.Passed > 0)
        {
            notes.Add($"{ReportText.Counted(search.Passed, "file")} not text");
        }

        var none = asked.Where(one => one is { Quoted: null, Declared.Count: 0, Outside.Count: 0 }).Select(one => $"'{ReportText.Printable(one.Symbol)}'").ToList();
        var head = new List<string>();

        if (count == 0)
        {
            head.Add(hits.Count == 0 ? "no use, and no line holds the name" : "no use");
        }
        else
        {
            head.Add(files.Count == 1 ? ReportText.Counted(count, "line") : $"{ReportText.Counted(count, "line")} in {ReportText.Counted(files.Count, "file")}");
        }

        if (elsewhere.Count > 0 && hits.Count + count > 0)
        {
            head[0] += $"; declared: {string.Join(", ", elsewhere.Select(part => $"{ReportText.Printable(part.Path)}:{GraphLines.Lines(part.Start, part.End)}"))}";
        }

        if (none.Count > 0 && hits.Count + count > 0)
        {
            head.Add($"{Undeclared}{string.Join(", ", none)}");
        }

        var partly = MayMiss(on, asked, holds);

        // The text of each line given, each file read once.
        var texts = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.Ordinal);
        var charsets = CharsetsNow();

        foreach (var file in files)
        {
            texts[file] = file.Length == 0 ? null : (await ReadLinesAsync(file, cancellationToken, charsets).ConfigureAwait(false)).Lines;
        }

        return new GraphUsesSaid(head, GraphLines.ByFile(places, (file, line) => texts.GetValueOrDefault(file) is { } lines && line >= 1 && line <= lines.Count ? lines[line - 1] : null), notes, partly, [.. declared.Where(Reads).Select(card => card.Id)], moved);

        // The one declaration asked of needs no name; a member of it only its own.
        (string? Type, string Name) Of(GraphUse use)
        {
            var (type, name) = use.Of.Id == single ? (null, string.Empty) : held.Contains(use.Of.Id) ? (string.Empty, use.Of.Name) : on.TypeAndName(use.Of);
            return CodeConfidences.Unsure(use.Confidence) ? (type, $"{name} ({use.Confidence})".TrimStart()) : (type, name);
        }

        bool Held(string path) => holds?.Invoke(path) != false;

        // A file's own lines say nothing of where in it the use stands.
        static (int From, int To) Span(GraphCard holder) => holder.Kind == CodeNodeKinds.File ? default : (holder.Start, holder.End);

        // A line that declares another of the name - a key of a configuration file, whose language nothing binds - is that one's, and no use.
        bool Declares(string path, int line)
            => on.IdAtLine(path, line) is { } id && on.Part(id, path) is { } part && part.Start == line && asked.Exists(one => one.Word == part.Name);
    }

    /// <summary>What an answer of who uses <paramref name="asked"/> may miss, of the files <paramref name="holds"/> takes.</summary>
    private List<string> MayMiss(CodebaseGraphQueries on, IEnumerable<AskedName> asked, Func<string, bool>? holds)
        => [.. asked.SelectMany(one => one.Declared).SelectMany(card => on.NotBound.Of(new(on.NotBound.LanguageOf(card.Id, card.Kind, card.SubKind, card.Path)) { Reached = [card.Id], Names = [card.Name], Holds = holds, MayRead = MayRead })).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// <c>uses</c> with <c>also</c>: the members that use one of each of <paramref name="groups"/> themselves, by file, a line each: what it uses of them in the order of its lines, for that order is what one asks for.
    /// A name is every declaration that carries it, so overloads are one. How many use some of the groups alone is counted by group, so none is told from a name asked wrongly; and one declared nowhere is said, sought as text.
    /// Linear in the uses.
    /// </summary>
    private async Task<GraphAnswer> TogetherAsync(CodebaseGraphQueries on, IReadOnlyList<IReadOnlyList<string>> groups, Func<string, bool>? holds, CancellationToken cancellationToken)
    {
        var asked = groups.Select(group => group.Select(symbol => AskedName.Of(on, symbol)).ToList()).ToList();
        var members = new Dictionary<(string Path, string Holder), (GraphCard Card, List<(int Line, int Group, string How, (string? Type, string Name) Of)> Uses)>();

        for (var group = 0; group < asked.Count; group++)
        {
            foreach (var use in on.UsesOf(asked[group].SelectMany(one => one.Declared).Select(card => card.Id).Distinct(StringComparer.Ordinal)))
            {
                Add(group, use.Path, use.Holder, use.Line, CodeConfidences.Unsure(use.Confidence) ? $"{use.How} ({use.Confidence})" : use.How == GraphUseHows.Calls ? string.Empty : use.How, on.TypeAndName(use.Of));
            }

            foreach (var name in asked[group].SelectMany(one => one.Outside).Distinct(StringComparer.Ordinal))
            {
                foreach (var reference in on.ReferencesToOutside(name, GraphRelations.Naming))
                {
                    Add(group, reference.Path, on.Outermost(reference.Holder), reference.Line, string.Empty, (null, name));
                }
            }
        }

        // What no binding tells: a quoted text, and a name nothing declares, each by the lines that hold it, all of them in one search.
        var texts = asked.SelectMany((group, at) => group.Where(one => one.IsText).Select(one => (Group: at, Name: one))).ToList();
        var names = texts.ConvertAll(text => text.Name);
        var alones = new long[texts.Count];
        var outsideAny = 0;
        var unread = new List<string>();

        if (texts.Count > 0)
        {
            var words = new GraphWords(names.SelectMany(name => name.Sought));
            var search = await TextSearchAsync(
                on,
                _ => line => WritingIn(names, words, line).Count > 0,
                take: null,
                hit =>
                {
                    var path = on.HeldPath(hit.Path) ?? hit.Path;

                    var holder = on.IdAtLine(path, (int)hit.Line) is { } id ? on.Part(id, path) : null;
                    var written = WritingIn(names, words, hit.Text);
                    var asking = holds?.Invoke(path) != false;

                    foreach (var (at, _) in written.Where(one => !one.Whole && asking))
                    {
                        alones[at]++;
                    }

                    if (holder is null)
                    {
                        outsideAny += asking && written.Exists(one => one.Whole) ? 1 : 0;
                        return;
                    }

                    foreach (var (at, _) in written.Where(one => one.Whole))
                    {
                        Add(texts[at].Group, path, on.Outermost(holder), (int)hit.Line, GraphSiteHows.Text, (null, texts[at].Name.Symbol));
                    }
                },
                read: null,
                cancellationToken).ConfigureAwait(false);
            unread.AddRange(search.LeftOut(ReportText.Printable));
        }

        // Where a way goes through is any file's; what is given is of those asked of, and of those the step may read.
        var given = members.Where(member => holds?.Invoke(member.Key.Path) != false).ToList();
        var hidden = given.Where(member => !MayRead(member.Key.Path)).Select(member => member.Key.Holder).ToHashSet(StringComparer.Ordinal);
        given.RemoveAll(member => !MayRead(member.Key.Path));
        var together = given.Where(member => member.Value.Uses.Select(use => use.Group).Distinct().Count() == groups.Count).ToList();

        var through = Through(on, members, groups.Count, together.Select(member => member.Key.Holder).ToHashSet(StringComparer.Ordinal), holds, hidden, out var stopped);

        // A name alone where it is one declaration's of all those said, after its type where it is not.
        var ambiguous = together.SelectMany(member => member.Value.Uses).Concat(through.SelectMany(member => member.Member.Uses)).Select(use => use.Of).Distinct().GroupBy(of => of.Name, StringComparer.Ordinal).Where(name => name.Count() > 1).Select(name => name.Key).ToHashSet(StringComparer.Ordinal);
        var sections = new List<GraphSection>();

        if (together.Count > 0)
        {
            sections.Add(Section(null, Listed(together.Select(member => (member.Key.Path, member.Value.Card, member.Value.Uses))), int.MaxValue));
        }

        // The nearest first: what goes through one member, a test's helper, is what is looked for most.
        foreach (var far in through.GroupBy(member => member.Steps, member => member.Member).OrderBy(far => far.Key))
        {
            sections.Add(Section($"{ReportText.Counted(far.Count(), "more member")} reach each through {(far.Key == 1 ? "one member they call" : $"{Number(far.Key)} members, one calling the next")}, after '>':", Listed(far), int.MaxValue));
        }

        var notes = new List<string>();
        var alone = given.Select(member => member.Value).Where(member => member.Uses.Select(use => use.Group).Distinct().Count() < groups.Count).ToList();

        if (alone.Count > 0)
        {
            notes.Add($"not all of them themselves: {string.Join(", ", groups.Select((group, at) => $"{ReportText.Counted(alone.Count(member => member.Uses.Exists(use => use.Group == at)), "member")} use {Said(group)}"))}");
        }

        var moved = together.Select(member => member.Key.Path).Distinct(StringComparer.Ordinal).Where(_since.Written.ContainsKey).Order(StringComparer.Ordinal).ToList();

        if (moved.Count > 0)
        {
            notes.Add(Moved(moved));
        }

        if (stopped.Count > 0)
        {
            const int Named = 5;
            var most = stopped.OrderByDescending(one => one.Value).ThenBy(one => one.Key, StringComparer.Ordinal).ToList();
            notes.Add($"not gone through: {ReportText.Counted(stopped.Values.Sum(), "call")} of an interface's or a base's member one of these answers, as any other may answer it there: {string.Join(", ", most.Take(Named).Select(one => $"{ReportText.Printable(one.Key)} {Number(one.Value)}"))}{(most.Count > Named ? $", {Number(most.Count - Named)} more" : string.Empty)}");
        }

        if (outsideAny > 0)
        {
            notes.Add($"{ReportText.Counted(outsideAny, "line")} hold a text or a name declared nowhere outside every declaration, so in no member");
        }

        notes.AddRange(Alone(names, alones));
        notes.AddRange(Notes(hidden.Count));
        notes.AddRange(unread);

        var head = new List<string> { $"{(together.Count == 0 ? "no member uses" : $"{ReportText.Counted(together.Count, "member")} use")} {string.Join(" and also ", groups.Select(Said))}" };

        if (asked.SelectMany(group => group).Where(one => one is { IsText: true, Quoted: null }).Select(one => $"'{ReportText.Printable(one.Symbol)}'").ToList() is { Count: > 0 } none)
        {
            head.Add($"{Undeclared}{string.Join(", ", none)}");
        }

        var all = asked.SelectMany(group => group).ToList();
        return new GraphAnswer(head, sections, notes, [.. all.SelectMany(one => one.Declared).Where(Reads).Select(card => card.Id).Distinct(StringComparer.Ordinal)], []).Partly(MayMiss(on, all, holds), 1);

        List<GraphEntry> Listed(IEnumerable<(string Path, GraphCard Card, List<(int Line, int Group, string How, (string? Type, string Name) Of)> Uses)> given)
        {
            var entries = new List<GraphEntry>();

            foreach (var file in given.GroupBy(member => member.Path, StringComparer.Ordinal).OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                var printed = ReportText.Printable(file.Key);
                var block = CodeGraphIds.FileId(file.Key);
                string? around = null;
                entries.Add(new(printed, Lines: 0, GoesOn: printed, Node: block) { NamesFile = true });

                foreach (var (_, card, uses) in file.OrderBy(member => member.Card.Start).ThenBy(member => member.Card.Id, StringComparer.Ordinal))
                {
                    entries.Add(new($"  {GraphLines.Named(on.TypeAndName(card), ref around)} {string.Join(", ", InOrder(uses))}", GoesOn: printed, Node: block));
                }
            }

            return entries;
        }

        static string Said(IReadOnlyList<string> group) => string.Join(" or ", group.Select(ReportText.Printable));

        void Add(int group, string path, GraphCard holder, int line, string how, (string? Type, string Name) of)
        {
            if (!members.TryGetValue((path, holder.Id), out var member))
            {
                members[(path, holder.Id)] = member = (holder, []);
            }

            member.Uses.Add((line, group, how, of));
        }

        // Its uses by line, those beside each other of one declaration together.
        IEnumerable<string> InOrder(List<(int Line, int Group, string How, (string? Type, string Name) Of)> uses)
        {
            var run = new List<string>();
            var was = string.Empty;

            foreach (var use in uses.OrderBy(use => use.Line).ThenBy(use => use.Group).ThenBy(use => use.Of.Name, StringComparer.Ordinal))
            {
                string? before = null;
                var name = ambiguous.Contains(use.Of.Name) ? GraphLines.Named(use.Of, ref before) : ReportText.Printable(use.Of.Name);
                var what = use.How.Length == 0 ? name : $"{use.How} {name}";

                if (what != was && run.Count > 0)
                {
                    yield return $"{string.Join(' ', run.Distinct(StringComparer.Ordinal))} {was}";
                    run.Clear();
                }

                was = what;
                run.Add(Number(use.Line));
            }

            yield return $"{string.Join(' ', run.Distinct(StringComparer.Ordinal))} {was}";
        }
    }

    /// <summary>
    /// The members that reach one of each group though they do not use one of each themselves: what uses a group's declarations is gone back from by who calls, makes or reads it, as the compiler bound that, however far, each
    /// member once a group by the nearest way. Of a group a member uses itself, its uses; of any other, the lines it goes on by and the way after them. Linear in the calls gone back over, a group.
    /// </summary>
    /// <param name="on">The view.</param>
    /// <param name="members">Every member that uses some group itself, by the file and the member.</param>
    /// <param name="groups">How many groups there are.</param>
    /// <param name="together">The members, by id, that use one of each themselves.</param>
    /// <param name="holds">Whether a file is one asked of; null for every one.</param>
    /// <param name="hidden">Takes those, by id, that are in files the step may not read: they are counted, not given.</param>
    /// <param name="stopped">The members of interfaces and bases one gone through answers, by name, with how many calls of each were not gone back over.</param>
    private List<((string Path, GraphCard Card, List<(int Line, int Group, string How, (string? Type, string Name) Of)> Uses) Member, int Steps)> Through(
        CodebaseGraphQueries on,
        Dictionary<(string Path, string Holder), (GraphCard Card, List<(int Line, int Group, string How, (string? Type, string Name) Of)> Uses)> members,
        int groups,
        HashSet<string> together,
        Func<string, bool>? holds,
        HashSet<string> hidden,
        out IReadOnlyDictionary<string, int> stopped)
    {
        var calls = new HashSet<(string Path, int Line, string Of)>();
        var ways = new List<Dictionary<string, (GraphCard Card, List<int> Lines, string? Next)>>();

        for (var group = 0; group < groups; group++)
        {
            var reached = new Dictionary<string, (GraphCard Card, List<int> Lines, string? Next)>(StringComparer.Ordinal);
            var next = new Queue<string>();

            foreach (var ((_, holder), member) in members.Where(member => member.Value.Uses.Exists(use => use.Group == group)).OrderBy(member => member.Key.Path, StringComparer.Ordinal).ThenBy(member => member.Key.Holder, StringComparer.Ordinal))
            {
                if (reached.TryAdd(holder, (member.Card, [], null)))
                {
                    next.Enqueue(holder);
                }
            }

            while (next.TryDequeue(out var at))
            {
                foreach (var use in on.UsesOf([at]).Where(use => Runs(use, at)))
                {
                    if (use.Of.Id != at)
                    {
                        calls.Add((use.Path, use.Line, use.Of.Id));
                        continue;
                    }

                    if (reached.TryGetValue(use.Holder.Id, out var was))
                    {
                        if (was.Next == at)
                        {
                            was.Lines.Add(use.Line);
                        }

                        continue;
                    }

                    reached[use.Holder.Id] = (use.Holder, [use.Line], at);
                    next.Enqueue(use.Holder.Id);
                }
            }

            ways.Add(reached);
        }

        stopped = calls.CountBy(call => MayRead(on.Card(call.Of).Path) ? Dotted(on.TypeAndName(on.Card(call.Of))) : "a member your reads do not reach").ToDictionary(StringComparer.Ordinal);
        var found = ways[0].Where(one => !together.Contains(one.Key) && ways.TrueForAll(reached => reached.ContainsKey(one.Key)) && holds?.Invoke(one.Value.Card.Path) != false).Select(one => one.Value.Card).ToList();
        hidden.UnionWith(found.Where(card => !MayRead(card.Path)).Select(card => card.Id));
        found.RemoveAll(card => !MayRead(card.Path));

        return found.ConvertAll(card =>
        {
            var uses = members.TryGetValue((card.Path, card.Id), out var member) ? member.Uses.ToList() : [];
            var steps = 0;

            for (var group = 0; group < groups; group++)
            {
                if (ways[group][card.Id] is (_, var lines, { }))
                {
                    var way = Way(ways[group], card.Id, out var count);
                    steps = Math.Max(steps, count);

                    // One way that leads to several names is said once.
                    uses.AddRange(lines.Distinct().Where(line => !uses.Exists(use => use.Line == line && use.Of == way)).Select(line => (line, group, string.Empty, way)).ToList());
                }
            }

            return ((card.Path, card, uses), steps);
        });

        static string Dotted((string? Type, string Name) of) => of.Type is { } type ? $"{type}.{of.Name}" : of.Name;

        // The first member gone on through and the last, by their own names, and how many are between; one in a file the step may not read has none here.
        (string? Type, string Name) Way(Dictionary<string, (GraphCard Card, List<int> Lines, string? Next)> reached, string from, out int steps)
        {
            var names = new List<string>();

            for (var at = reached[from].Next; at is not null; at = reached[at].Next)
            {
                names.Add(MayRead(reached[at].Card.Path) ? on.TypeAndName(reached[at].Card).Name : "a member your reads do not reach");
            }

            steps = names.Count;
            return (null, steps > 3 ? $"> {names[0]} > {ReportText.Counted(steps - 2, "member")} > {names[^1]}" : $"> {string.Join(" > ", names)}");
        }

        // What runs a member's code: a call, a value made of a type whose constructor it is, a property read, a method handed on; a field's value is there already.
        bool Runs(GraphUse use, string of)
            => use.Holder.Id != of && on.KindOfNode(of) == CodeNodeKinds.Member
                && (use.How is GraphUseHows.Calls or GraphUseHows.Makes || (use.How == GraphUseHows.Uses && on.Card(of).SubKind != CodeSubKinds.Field));
    }

    /// <summary>Of each of <paramref name="asked"/> written after another name, how many lines hold it alone, where any does.</summary>
    private static IEnumerable<string> Alone(List<AskedName> asked, long[] alone)
        => asked.Zip(alone).Where(one => one.Second > 0).Select(one => WithoutScope(one.Second, one.First.Word, one.First.After!));

    /// <summary>Which of <paramref name="asked"/>, by its place, <paramref name="line"/> writes, and whether with the name it is written after, where it is; all told in one pass over the line.</summary>
    private static List<(int At, bool Whole)> WritingIn(List<AskedName> asked, GraphWords words, string line)
    {
        var held = words.In(line);
        return held.Count == 0 ? [] : [.. asked.Index().Where(one => held.Contains(one.Item.Word)).Select(one => (one.Index, one.Item.After is null || held.Contains(one.Item.After)))];
    }

    private const string Undeclared = "declared nowhere here, so searched as text: ";

    private static string Moved(IEnumerable<string> files) => $"written since the graph took it in, so its lines may have moved: {string.Join(", ", files.Select(ReportText.Printable))}";

    /// <summary>One name <c>uses</c> is asked of, read: its value where it is quoted, the declarations it names here, or those outside the repository.</summary>
    /// <param name="Symbol">The name, as it was written.</param>
    /// <param name="Quoted">The text it quotes; null where it quotes none.</param>
    /// <param name="Declared">Every declaration here that carries it.</param>
    /// <param name="Outside">The declarations outside the repository it names, where none here does.</param>
    /// <param name="Word">What a line that writes it holds.</param>
    /// <param name="After">
    /// Of a name declared nowhere and written after another, that name, which its line holds too: its last name alone is most often another's, so lines that hold only that are counted.
    /// </param>
    private sealed record AskedName(string Symbol, string? Quoted, IReadOnlyList<GraphCard> Declared, IReadOnlyList<string> Outside, string Word, string? After)
    {
        /// <summary>Whether only the text of the files can tell where it is: no declaration is named.</summary>
        public bool IsText => Declared.Count == 0 && Outside.Count == 0;

        /// <summary>What a search looks for it by.</summary>
        public IEnumerable<string> Sought => After is null ? [Word] : [Word, After];

        public static AskedName Of(CodebaseGraphQueries on, string symbol)
        {
            var quoted = CodebaseGraphQueries.QuotedValue(symbol);
            var declared = quoted is null ? on.Declared(symbol) : [];
            var outside = quoted is null && declared.Count == 0 ? on.OutsideNamed(symbol) : [];
            var scoped = quoted is null && declared.Count == 0 && outside.Count == 0 ? Scoped(symbol) : null;
            var word = quoted ?? (declared.Count > 0 ? declared[0].Name : outside.Count > 0 ? outside[0].Split('.', ':', '\\')[^1] : scoped?.Name ?? symbol);
            return new(symbol, quoted, declared, outside, word, scoped?.Scope);
        }
    }

    /// <summary>Places on one line: each file by its path with its lines; <paramref name="counted"/>, the first three files alone, each with how many.</summary>
    private static string Placed(IEnumerable<(string Path, int Line)> places, bool counted = false)
    {
        var files = places.GroupBy(place => place.Path, place => place.Line, StringComparer.Ordinal).OrderBy(file => file.Key, StringComparer.Ordinal).ToList();

        return !counted ? string.Join(", ", files.Select(file => $"{ReportText.Printable(file.Key)}:{string.Join(' ', file.Distinct().Order().Select(line => Number(line)))}"))
            : string.Join(", ", files.OrderByDescending(file => file.Count()).ThenBy(file => file.Key, StringComparer.Ordinal).Take(3).Select(file => $"{ReportText.Printable(file.Key[(file.Key.LastIndexOf('/') + 1)..])} {Number(file.Count())}"))
                + (files.Count > 3 ? $", {Number(files.Count - 3)} more" : string.Empty);
    }

}

/// <summary>What <c>uses</c> says of the names asked of, before it is laid in pages.</summary>
/// <param name="Head">The lines it begins with: how many lines use them, where they are declared, which are declared nowhere.</param>
/// <param name="Places">The uses, listed by file (<see cref="GraphLines.ByFile"/>); empty where there is none.</param>
/// <param name="Notes">What it ends with: what the text holds that is no use, and what was not read.</param>
/// <param name="NotBound">What it may miss (<see cref="CodebaseGraphNotBound"/>).</param>
/// <param name="Nodes">The declarations asked of that the step may read, by id.</param>
/// <param name="Written">The files among those listed that were written since the graph took them in, by path: their lines are the graph's, and may have moved.</param>
internal sealed record GraphUsesSaid(IReadOnlyList<string> Head, IReadOnlyList<GraphEntry> Places, IReadOnlyList<string> Notes, IReadOnlyList<string> NotBound, IReadOnlyList<string> Nodes, IReadOnlyList<string> Written);
