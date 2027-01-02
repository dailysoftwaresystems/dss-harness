using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>One file a change is compared in, as the change found it and as it left it.</summary>
/// <param name="Path">The file's path, relative to the tree with forward separators.</param>
/// <param name="Then">Its extract before the change, read to be compared (<see cref="CodeFileInput.Compared"/>); null where there was none.</param>
/// <param name="Now">Its extract after it; null where there is none.</param>
internal sealed record CodeComparedSides(string Path, FileExtract? Then, FileExtract? Now)
{
    /// <summary>Its language; null where none reads it.</summary>
    public string? Language { get; init; }

    /// <summary>Whether a compiler binds its language, so all that a file of it says is what it declares: that it is there, or where, is nothing.</summary>
    public bool Compiled { get; init; }

    /// <summary>Whether it is code a project builds (<see cref="ICodeGraphExtractor.BuiltBy"/>): moved as it was, it is the same code.</summary>
    public bool Built { get; init; }

    /// <summary>Whether what it declares is named by where it stands (<see cref="ICodeGraphExtractor.NamesByPath"/>).</summary>
    public bool Named { get; init; }

    /// <summary>Whether an import of a module runs it (<see cref="ICodeGraphExtractor.ImportsRun"/>).</summary>
    public bool ImportsRun { get; init; }

    /// <summary>Whether the file itself changed, whatever its code says: it is no text, or what changed is not what it holds.</summary>
    public bool Itself { get; init; }

    /// <summary>Whether all its code together is alike on both sides, whichever lines it stands on: the tokens of no declaration of it changed.</summary>
    public bool Alike => Then?.CodeWhole is { } was && was == Now?.CodeWhole;
}

/// <summary>
/// What of the code of a tree a change changed, in the graph's words (<see cref="GraphAffecting"/>): each declaration by its
/// symbol, with its own tokens before the change and after it (<see cref="CodeOwnCode"/>), wherever its code stands - never by
/// lines and never by file. So a comment, white space, a line broken elsewhere, a <c>#region</c>, a <c>#pragma</c>, a
/// <c>#nullable</c>, a member moved within its type or to another part of it, a type moved to another file, a file renamed and
/// a namespace written another way are no change; a member's code or signature, an attribute, an initializer and a type's head
/// are, and so is how a value of the type lies in memory (<see cref="CodeOwnCode.Lies"/>). A <c>using</c>, an import and a namespace change each declaration a reference of whose code binds to another
/// declaration by it, in whichever file, and no other. What a condition leaves to a build is told build by build
/// (<see cref="FileExtract.Builds"/>); a file its compiler bound to nothing, before the change or after it, is a change itself where it writes otherwise
/// than what lays it out and nothing else of it is told, for no reference of it says what a <c>using</c> moved; and the order of the members of a type given a value by those whose value may be
/// another by it (<see cref="CodeOrder"/>). The work is linear in what the compared files declare, in the references of
/// the files whose binding the change moved, and in what the calls of static values run whose place may say what they are, walked once for them all.
/// </summary>
internal static class CodebaseCodeChanges
{
    /// <summary>The kinds an edge to what a declaration's code names is of.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Named = [.. CodeEdgeKinds.Referenced.Where(kind => kind != CodeEdgeKinds.ProjectReference).Select(kind => (GraphSide.Out, kind))];

    /// <summary>What a change of <paramref name="files"/> changed, those of each file together, in their order.</summary>
    /// <param name="files">Each file it is compared in.</param>
    /// <param name="then">The view of the tree before it.</param>
    /// <param name="now">The view of the tree after it.</param>
    /// <param name="bound">Each file whose extract the two views hold otherwise, with both, whether or not the change touched it.</param>
    /// <param name="relinked">Each node whose edges either view was linked otherwise for than the tree both are made of; null where that is not known, so any may be.</param>
    /// <param name="standing">Reads a file the change did not touch, to be compared: where a type it changed a part of has another.</param>
    public static async Task<IReadOnlyList<GraphAffecting>> OfAsync(
        IReadOnlyList<CodeComparedSides> files,
        CodebaseGraphQueries then,
        CodebaseGraphQueries now,
        IEnumerable<(string Path, FileExtract? Then, FileExtract? Now)> bound,
        IReadOnlyCollection<string>? relinked,
        Func<string, Task<FileExtract?>> standing)
    {
        var (was, made) = (Codes(files, file => file.Then), Codes(files, file => file.Now));
        var moved = Moved(files, was, made);
        var compared = files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var parts = new Dictionary<string, FileExtract?>(StringComparer.Ordinal);
        var changes = new List<GraphAffecting>();

        // Where each change stands among them, by its file and its declaration, and each declaration's first by itself.
        var told = new HashSet<(string Path, string? Id)>();
        var placed = new Dictionary<string, int>(StringComparer.Ordinal);
        var changed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (id, own) in made)
        {
            Work.Step();
            await CompareAsync(id, was.GetValueOrDefault(moved.Was(id)), own).ConfigureAwait(false);
        }

        foreach (var (id, own) in was)
        {
            Work.Step();

            if (moved.Now(id) == id && !made.ContainsKey(id))
            {
                await CompareAsync(id, own, null).ConfigureAwait(false);
            }
        }

        Reordered();

        foreach (var file in files)
        {
            Work.Step();

            if (file.Itself || OutsideChanged(file, moved) || (!file.Compiled && EdgesDiffer(CodeGraphIds.FileId(file.Path), CodeGraphIds.FileId(file.Path))) || RunsOtherwise(file))
            {
                Tell(new GraphAffecting(file.Path));
            }
        }

        Rebound();
        Unbound();

        var order = files.Select((file, at) => (file.Path, at)).ToDictionary(file => file.Path, file => file.at, StringComparer.Ordinal);
        return [.. changes.OrderBy(change => order.GetValueOrDefault(change.Path, files.Count)).ThenBy(change => change.Path, StringComparer.Ordinal).ThenBy(change => change.Id, StringComparer.Ordinal)];

        // The declaration's own code compared, with that of its parts in files the change did not touch where what it touched
        // says otherwise: a head restated on a part added or taken out says nothing new.
        async Task CompareAsync(string id, OwnCode? before, OwnCode? after)
        {
            var (one, other) = (before?.Pieces ?? [], after?.Pieces ?? []);

            if (one.SetEquals(other))
            {
                return;
            }

            var rest = then.PartsOf(moved.Was(id)).Concat(now.PartsOf(id)).Select(part => part.Path).Where(path => !compared.Contains(path)).Distinct(StringComparer.Ordinal).ToList();

            if (rest.Count > 0)
            {
                var kept = new HashSet<string>(StringComparer.Ordinal);

                foreach (var path in rest)
                {
                    kept.UnionWith(CodeOwnCode.Pieces((await StandingAsync(path).ConfigureAwait(false))?.Codes?.GetValueOrDefault(QualifiedName.Of(id)) ?? string.Empty));
                }

                (one, other) = ([.. one, .. kept], [.. other, .. kept]);
            }

            if (one.SetEquals(other) || !Held(id, (after ?? before)!))
            {
                return;
            }

            one.SymmetricExceptWith(other);
            var own = (after ?? before)!;
            changed.Add(id);
            var part = PartOf(own.Kind ?? now.KindOfNode(id) ?? then.KindOfNode(moved.Was(id)), one);
            Tell(new GraphAffecting(own.Path) { Id = id, Part = part == GraphAffecting.Own && InitializesOtherwise(id) ? null : part });
        }

        void Tell(GraphAffecting change)
        {
            Work.Step();
            told.Add((change.Path, change.Id));

            if (change.Id is { } id)
            {
                placed.TryAdd(id, changes.Count);
            }

            changes.Add(change);
        }

        // Whether the initializer of a member, its tokens the same, runs another constructor, conversion or method than it did:
        // one its member's type says.
        bool InitializesOtherwise(string id) => !Binds(then, moved.Was(id), moved.Now).SetEquals(Binds(now, id, one => one));

        static HashSet<string> Binds(CodebaseGraphQueries view, string id, Func<string, string> named)
            => Work.Each(view.PartsOf(id)).SelectMany(part => Work.Each(part.Node.InitializedBy ?? [])).Select(named).ToHashSet(StringComparer.Ordinal);

        async Task<FileExtract?> StandingAsync(string path) => parts.TryGetValue(path, out var part) ? part : parts[path] = await standing(path).ConfigureAwait(false);

        // Of each part of a type both sides hold, the members whose value may be another by the order they stand in now: a static
        // one's own, and what makes the type, or what prints it, for a value's.
        void Reordered()
        {
            var before = files.Where(file => !file.Alike).SelectMany(file => (file.Then?.CodeOrders ?? []).Select(order => (file.Path, Order: order)))
                .ToLookup(one => (moved.Now(one.Order.Type.Whole()), one.Order.Build, one.Order.Part));

            var orders = new List<(string Path, char Part, IReadOnlyList<string> Otherwise, List<(string Member, IReadOnlyList<string> Statics, IReadOnlyList<string> Instances)> Fed)>();

            foreach (var (path, order) in files.Where(file => !file.Alike).SelectMany(file => (file.Now?.CodeOrders ?? []).Select(order => (file.Path, Order: order))))
            {
                Work.Step();
                var type = order.Type.Whole();
                var sides = before[(type, order.Build, order.Part)].ToList();

                if ((sides.Count == 1 ? sides[0].Order : sides.FirstOrDefault(side => side.Path == path).Order) is not { } then)
                {
                    continue;
                }

                var stood = then.Members.Select(member => moved.Now(member.Id)).ToList();
                var otherwise = order.Part == CodeOrder.Listed ? order.Members.Select(member => member.Id).SequenceEqual(stood, StringComparer.Ordinal) ? [] : [type]
                    : CodeOrder.Otherwise(stood, order.Members).ToList();

                orders.Add((path, order.Part, order.Part == CodeOrder.Static ? otherwise : [.. otherwise.Take(1).Select(_ => type)], order.Part == CodeOrder.Static ? Fed(then, order) : []));
            }

            // What the sources of every order run is walked once for them all.
            var keeping = Keeping(orders.SelectMany(order => order.Fed).SelectMany(fed => fed.Statics.Concat(fed.Instances)));

            foreach (var (path, orderOf, otherwise, fed) in orders)
            {
                Work.Step();
                var otherwiseFed = fed.Where(one => one.Statics.Any(keeping.InStatics.Contains) || one.Instances.Any(keeping.InInstances.Contains)).Select(one => one.Member);

                foreach (var member in otherwise.Union(otherwiseFed, StringComparer.Ordinal))
                {
                    var part = orderOf switch { CodeOrder.Static => GraphAffecting.Own, CodeOrder.Making => GraphAffecting.Making, CodeOrder.Printed => GraphAffecting.Printed, _ => null };
                    Work.Step();

                    if (!placed.TryGetValue(member, out var at))
                    {
                        changed.Add(member);
                        Tell(new GraphAffecting(path) { Id = member, Part = part });
                    }
                    else
                    {
                        changes[at] = changes[at] with { Part = Together(changes[at].Part, part) };
                    }
                }
            }
        }

        // The static members given a value of what others call before them too, more or fewer times than it was - one put in, taken out or given another value, before one whose own
        // tokens stand -, each with what it calls so: a source by itself, which may keep something in a static value from one call to the next, and, where a static value that others
        // name before it too is named more or fewer times, whatever it calls, which may keep something in that very instance.
        List<(string Member, IReadOnlyList<string> Statics, IReadOnlyList<string> Instances)> Fed(CodeOrder before, CodeOrder after)
        {
            var was = MetBefore(then, before, moved.Now);
            var fed = new List<(string Member, IReadOnlyList<string> Statics, IReadOnlyList<string> Instances)>();

            foreach (var (member, met) in MetBefore(now, after, id => id))
            {
                Work.Step();

                if (!was.TryGetValue(member, out var stood))
                {
                    continue;
                }

                var otherwise = met.Where(one => stood.TryGetValue(one.Key, out var old) && old.Times != one.Value.Times).ToList();
                IReadOnlyList<string> statics = [.. otherwise.Where(one => one.Value.Runs).Select(one => one.Key)];
                IReadOnlyList<string> instances = otherwise.Any(one => !one.Value.Runs && IsKept(one.Key)) ? [.. met.Where(one => one.Value.Runs).Select(one => one.Key)] : [];

                if (statics.Count + instances.Count > 0)
                {
                    fed.Add((member, statics, instances));
                }
            }

            return fed;
        }

        // Of each member, how often each of what its value runs or names is run or named by the values before it.
        static Dictionary<string, Dictionary<string, (bool Runs, int Times)>> MetBefore(CodebaseGraphQueries view, CodeOrder order, Func<string, string> named)
        {
            var (met, times) = (new Dictionary<string, Dictionary<string, (bool Runs, int Times)>>(StringComparer.Ordinal), new Dictionary<string, int>(StringComparer.Ordinal));

            foreach (var member in order.Members.Where(member => member.Reads))
            {
                var its = new Dictionary<string, (bool Runs, int Times)>(StringComparer.Ordinal);

                foreach (var step in Edges(view, member.Id).Where(step => step.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates or CodeEdgeKinds.Uses))
                {
                    var to = named(step.To);
                    its[to] = (step.Kind != CodeEdgeKinds.Uses || (its.TryGetValue(to, out var known) && known.Runs), times.GetValueOrDefault(to));
                }

                met[named(member.Id)] = its;

                foreach (var to in its.Keys)
                {
                    times[to] = times.GetValueOrDefault(to) + 1;
                }
            }

            return met;
        }

        // Whether it is a static value that is no constant: one for all who name it.
        bool IsKept(string id) => VariableOf(id) is { } node && IsShared(node);

        ExtractNode? VariableOf(string id) => now.PartsOf(id).Select(part => part.Node).FirstOrDefault() is { } node && ExtractMembers.IsVariable(node) ? node : null;

        static bool IsShared(ExtractNode node)
            => node.SubKind != "constant" && node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal) && !node.Modifiers.Contains(CodeModifiers.Constant, StringComparer.Ordinal);

        // Those of what the sources run, themselves among it, where one call leaves what the next one finds: in a static value that is no constant, and in a field of an instance
        // that may be given another value. Each is walked once.
        (HashSet<string> InStatics, HashSet<string> InInstances) Keeping(IEnumerable<string> sources)
        {
            var callers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var (statics, instances) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

            _ = Walks.Walk.Visit(sources, id => id, Runs, comparer: StringComparer.Ordinal).Count();
            return (Callers(statics), Callers(instances));

            HashSet<string> Callers(HashSet<string> keeping) => [.. Walks.Walk.Visit(keeping.ToList(), id => id, id => callers.GetValueOrDefault(id) ?? [], comparer: StringComparer.Ordinal)];

            List<string> Runs(string id)
            {
                var runs = new List<string>();

                foreach (var step in Edges(now, id).Where(step => step.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates or CodeEdgeKinds.Uses))
                {
                    if (VariableOf(step.To) is { } value)
                    {
                        if (IsShared(value))
                        {
                            statics.Add(id);
                        }
                        else if (value.SubKind == CodeSubKinds.Field && !value.Modifiers.Contains("readonly", StringComparer.Ordinal))
                        {
                            instances.Add(id);
                        }
                    }
                    else if (now.PartsOf(step.To).Any())
                    {
                        (callers.TryGetValue(step.To, out var held) ? held : callers[step.To] = []).Add(id);
                        runs.Add(step.To);
                    }
                }

                return runs;
            }
        }

        // What two parts of one declaration changed are: a value's making and what prints it both, never more than the two; its whole where either is.
        static string? Together(string? one, string? other)
            => one == other ? one
                : one is GraphAffecting.Making or GraphAffecting.Printed or GraphAffecting.MakingAndPrinted && other is GraphAffecting.Making or GraphAffecting.Printed ? GraphAffecting.MakingAndPrinted
                : null;

        // Whether the modules the file imports to run them are others.
        bool RunsOtherwise(CodeComparedSides file)
            => file is { ImportsRun: true, Then: { } was, Now: { } made }
                && !new CodeImportedNames(was, then, file.Path).Run().Select(moved.Now).ToHashSet(StringComparer.Ordinal).SetEquals(new CodeImportedNames(made, now, file.Path).Run());

        // Each file no other change is told of that writes otherwise what only its binding tells.
        void Unbound()
        {
            var said = told.Select(change => change.Path).ToHashSet(StringComparer.Ordinal);

            foreach (var file in files.Where(file => !said.Contains(file.Path)))
            {
                Work.Step();

                if (WritesUnbound(file))
                {
                    Tell(new GraphAffecting(file.Path));
                }
            }
        }

        // Whether a file a compiler binds writes otherwise what only its binding tells - a using, an import, code no build compiles - where a side of it is bound to
        // nothing: no reference says what that moves, so the file is what changed, and what is lacking of its project is said of it.
        bool WritesUnbound(CodeComparedSides file)
            => file.Compiled && Written(file.Then) != Written(file.Now) && (IsUnbound(then, file.Path) || IsUnbound(now, file.Path));

        static string Written(FileExtract? extract) => extract?.CodeWritten ?? NothingWritten;

        static bool IsUnbound(CodebaseGraphQueries view, string path) => view.ExtractOf(path)?.Unbound is not null;

        // Whether a build compiles it: one neither view holds, of a file its compiler reads, is under a condition no build meets.
        bool Held(string id, OwnCode own) => Holds(then, moved.Was(id)) || Holds(now, id) || !(Read(then, own.Path) || Read(now, own.Path));

        static bool Read(CodebaseGraphQueries view, string path) => view.ExtractOf(path) is { Bound: true, Nodes.Count: > 0 };

        static bool Holds(CodebaseGraphQueries view, string id) => view.KindOfNode(id) is not null;

        // What of a declaration the pieces that differ are.
        static string? PartOf(string? kind, IReadOnlySet<string> differing)
        {
            var makes = differing.Any(piece => piece[0] == CodeOwnCode.Makes);
            return kind == CodeNodeKinds.Type ? (makes && differing.All(piece => piece[0] == CodeOwnCode.Makes) ? GraphAffecting.Making
                    : differing.Count > 0 && differing.All(piece => piece[0] == CodeOwnCode.Lies) ? GraphAffecting.Layout : null)
                : makes ? null
                : GraphAffecting.Own;
        }

        // Each declaration whose code stands as it was and a reference of whose binds otherwise.
        void Rebound()
        {
            var counted = new Dictionary<string, (string Path, bool Named, Dictionary<string, int> Counts)>(StringComparer.Ordinal);

            // The names of each declaration's code that its file's imports bind otherwise.
            var imported = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

            foreach (var (path, before, after) in bound)
            {
                Count(path, before, moved.Now, 1);
                Count(path, after, id => id, -1);
            }

            foreach (var (id, (path, _, counts)) in counted)
            {
                Work.Step();

                if (changed.Contains(id) || counts.Where(count => count.Value != 0).Select(count => count.Key[0]).ToHashSet() is not { Count: > 0 } differing)
                {
                    continue;
                }

                var kind = now.KindOfNode(id);

                if (kind is CodeNodeKinds.Type or CodeNodeKinds.Member or CodeNodeKinds.Section && Holds(then, moved.Was(id)))
                {
                    Tell(new GraphAffecting(path)
                    {
                        Id = id,
                        Rebound = true,
                        Part = kind == CodeNodeKinds.Type ? (differing.SetEquals([Implied]) ? GraphAffecting.Making : null)
                            : now.PartsOf(id).Any(part => part.Node.Initialized) ? null
                            : GraphAffecting.Own,
                    });
                }
            }

            // Of code no compiler binds, what each declaration's names lead to, as the graph links them: whichever file it is in,
            // for what a name reaches through another file's imports moves with them.
            var compiled = files.Where(file => file.Compiled).Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

            foreach (var id in Work.Each(relinked ?? NotCompiled()))
            {
                if (Unbound(id) is { } path && EdgesDiffer(moved.Was(id), id))
                {
                    Rebinds(id, path);
                }
            }

            // And what its files' imports bind each name it uses to, as a set: code outside the repository, which no link says, and
            // each of the repository's where several imports bind one name, whose link is to candidates or to the first. In each
            // file compared, and in each that takes a name from one whose imports pass others on than they did.
            var sides = files.Where(file => !file.Compiled).ToDictionary(file => file.Path, StringComparer.Ordinal);
            var boundThen = new CodeBoundNames(then, path => sides.TryGetValue(path, out var side) ? side.Then : then.ExtractOf(path), moved.Now);
            var boundNow = new CodeBoundNames(now, path => sides.TryGetValue(path, out var side) ? side.Now : now.ExtractOf(path), id => id);
            var taking = new HashSet<string>(StringComparer.Ordinal);

            _ = Walks.Walk.Visit(sides.Keys.Where(PassesOtherwise), path => path, path => ImportersOf(path).Where(importer => PassesOtherwise(importer) || boundNow.PassesWhole(importer, path)), comparer: StringComparer.Ordinal).Count();

            bool PassesOtherwise(string path) => !boundThen.PassedBy(path).SetEquals(boundNow.PassedBy(path));

            // What imports it, each a file whose own names are asked too, whether or not it passes them on.
            List<string> ImportersOf(string path)
            {
                List<string> importers = [.. new[] { then, now }
                    .SelectMany(view => view.Steps(CodeGraphIds.FileId(path), [(GraphSide.In, CodeEdgeKinds.Imports)]))
                    .Select(step => CodeGraphIds.PathOf(step.To)).OfType<string>()
                    .Where(importer => !compiled.Contains(importer))
                    .Distinct(StringComparer.Ordinal)];
                taking.UnionWith(importers);
                return importers;
            }

            foreach (var path in sides.Where(side => side.Value is { Then: not null, Now: not null }).Select(side => side.Key).Union(taking, StringComparer.Ordinal))
            {
                var (before, after) = (boundThen.Of(path), boundNow.Of(path));
                var was = before.ToDictionary(one => moved.Now(one.Key), one => one.Value, StringComparer.Ordinal);

                foreach (var id in was.Keys.Union(after.Keys, StringComparer.Ordinal))
                {
                    Work.Step();

                    if (!Holds(then, moved.Was(id)) || !Holds(now, id))
                    {
                        continue;
                    }

                    var otherwise = new HashSet<(string Name, string To)>(was.GetValueOrDefault(id) ?? []);
                    otherwise.SymmetricExceptWith(after.GetValueOrDefault(id) ?? []);

                    if (otherwise.Count > 0)
                    {
                        (imported.TryGetValue(id, out var names) ? names : imported[id] = new(StringComparer.Ordinal)).UnionWith(otherwise.Select(one => one.Name[(one.Name.LastIndexOf('.') + 1)..]));
                        Rebinds(id, path);
                    }
                }
            }

            OnWays();

            // Of each declaration told, and of each that writes otherwise, the names it writes as it did that bind otherwise and have a say in what a
            // variable of its file is given as that is loaded: told of the one that is told so already, else as a change of its own.
            void OnWays()
            {
                var (written, writes) = (new Dictionary<string, ILookup<string, ExtractReference>>(StringComparer.Ordinal), new Dictionary<string, ILookup<string, ExtractReference>>(StringComparer.Ordinal));

                var rebound = Work.Each(changes.Index()).Where(change => change.Item is { Rebound: true, Id: not null }).ToDictionary(change => (change.Item.Path, change.Item.Id!), change => change.Index);

                foreach (var id in rebound.Keys.Select(change => change.Item2).Union(changed, StringComparer.Ordinal).ToList())
                {
                    Work.Step();

                    foreach (var path in now.PartsOf(id).Where(part => part.Node.OnWay).Select(part => part.Path).Distinct(StringComparer.Ordinal))
                    {
                        var (before, after) = (BoundIn(then, moved.Was(id), written, moved.Now), BoundIn(now, id, writes, one => one));
                        var names = Work.Each(ReferencesOf(now, path, id, writes)).Where(reference => reference.Way is not null).Select(reference => reference.Name).Distinct(StringComparer.Ordinal)
                            .Where(name => before.TryGetValue(name, out var was) && (!was.SetEquals(after[name]) || imported.GetValueOrDefault(id)?.Contains(name) == true))
                            .Order(StringComparer.Ordinal).ToList();

                        if (names.Count == 0)
                        {
                            continue;
                        }

                        var said = string.Join(' ', names);

                        if (rebound.TryGetValue((path, id), out var at))
                        {
                            changes[at] = changes[at] with { Names = said };
                        }
                        else
                        {
                            Tell(new GraphAffecting(path) { Id = id, Rebound = true, Names = said });
                        }
                    }
                }
            }

            // What each name the code of a declaration writes binds to: as its compiler says, else by the lines of the links, one of a declaration
            // of no name its line writes any of that line's.
            static Dictionary<string, HashSet<string>> BoundIn(CodebaseGraphQueries view, string id, Dictionary<string, ILookup<string, ExtractReference>> known, Func<string, string> named)
            {
                var bound = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                var links = view.Affecting.SureAt(id, Named).SelectMany(step => step.Lines.Select(line => (line, step.To))).Distinct().ToLookup(one => one.line, one => one.To);

                foreach (var line in view.PartsOf(id).Select(part => part.Path).Distinct(StringComparer.Ordinal).SelectMany(path => ReferencesOf(view, path, id, known)).GroupBy(reference => reference.Line))
                {
                    foreach (var reference in line)
                    {
                        Work.Step();
                        _ = bound.TryAdd(reference.Name, new(StringComparer.Ordinal));
                        bound[reference.Name].UnionWith((reference.Targets ?? []).Select(named));
                    }

                    var names = line.Where(reference => reference.Targets is null).Select(reference => reference.Name).ToHashSet(StringComparer.Ordinal);

                    var others = new List<string>();

                    foreach (var to in Work.Each(names.Count > 0 ? links[line.Key] : []))
                    {
                        (view.PartsOf(to) is [var part, ..] && names.Contains(part.Node.Name) ? (ICollection<string>)bound[part.Node.Name] : others).Add(named(to));
                    }

                    foreach (var name in others.Count > 0 ? names : [])
                    {
                        bound[name].Add(string.Join('\0', others.Order(StringComparer.Ordinal)));
                    }
                }

                return bound;
            }

            static IEnumerable<ExtractReference> ReferencesOf(CodebaseGraphQueries view, string path, string id, Dictionary<string, ILookup<string, ExtractReference>> known)
                => (known.TryGetValue(path, out var its) ? its : known[path] = Work.Each(view.ExtractOf(path)?.References ?? []).ToLookup(reference => reference.From.Whole(), StringComparer.Ordinal))[id];

            // Where a link says not which nodes it linked otherwise, those of each file no compiler binds: a file is asked that
            // once, and nothing of one a compiler binds is looked at.
            IEnumerable<string> NotCompiled()
                => Work.Each(now.Files.Keys).Where(path => !compiled.Contains(path) && now.BoundOf(path) == false).SelectMany(now.InFile).Distinct(StringComparer.Ordinal);

            // The file that holds a node of no compiler's binding; null for any other, and for one whose own code changed.
            string? Unbound(string id)
                => !changed.Contains(id) && now.KindOfNode(id) is not null && (CodeGraphIds.PathOf(id) ?? now.PartsOf(id).Select(part => part.Path).FirstOrDefault()) is { } path
                    && !compiled.Contains(path) && now.BoundOf(path) == false ? path : null;

            // What a file's top does, by its own node or its module's, is the file's.
            void Rebinds(string id, string path)
            {
                var own = now.KindOfNode(id) is CodeNodeKinds.File or CodeNodeKinds.Namespace ? null : id;

                Work.Step();

                if (!told.Contains((path, own)))
                {
                    Tell(new GraphAffecting(path) { Id = own, Rebound = true });
                }
            }

            void Count(string path, FileExtract? extract, Func<string, string> named, int by)
            {
                if (extract is not { Bound: true })
                {
                    return;
                }

                foreach (var reference in extract.References)
                {
                    Work.Step();
                    var from = named(reference.From.Whole());

                    if (!counted.TryGetValue(from, out var its) || (by < 0 && !its.Named))
                    {
                        counted[from] = its = (path, by < 0, its.Counts ?? new Dictionary<string, int>(StringComparer.Ordinal));
                    }

                    var said = $"{(reference.Implied ? Implied : ' ')}{reference.Kind} {Of(reference.Constructor, named)} {Of(reference.Targets is null ? null : reference.SureTargets(), named)}";
                    its.Counts[said] = its.Counts.GetValueOrDefault(said) + by;
                }
            }
        }

        bool EdgesDiffer(string before, string after)
            => Holds(then, before) && Holds(now, after)
                && !Edges(then, before).Select(edge => (edge.Kind, moved.Now(edge.To))).ToHashSet().SetEquals(Edges(now, after).Select(edge => (edge.Kind, edge.To)));

        static IEnumerable<GraphStep> Edges(CodebaseGraphQueries view, string id) => Work.Each(view.StepsBySet(id, Named)).Where(step => !CodeConfidences.Unsure(step.Confidence));

        static string Of(IEnumerable<string>? ids, Func<string, string> named) => ids is null ? "-" : string.Join('\u0001', ids.Select(named).Order(StringComparer.Ordinal));
    }

    /// <summary>What a file that writes nothing writes (<see cref="FileExtract.CodeWritten"/>).</summary>
    private static readonly string NothingWritten = CodeOwnCode.Piece(CodeOwnCode.Says, []);

    /// <summary>What a reference no code writes, made for a type, begins what it is counted by with: its base's constructor, run as a value is made.</summary>
    private const char Implied = 'i';

    /// <summary>Whether the code of <paramref name="file"/> no declaration holds, or that a file with none of it is there, is otherwise than it was.</summary>
    private static bool OutsideChanged(CodeComparedSides file, Moves moved) => file switch
    {
        { Then: null, Now: null } or { Alike: true } => false,
        { Then: { } then, Now: { } now } => !string.Equals(then.CodeOutside, now.CodeOutside, StringComparison.Ordinal),
        { Compiled: true } => (file.Then ?? file.Now)!.CodeOutside is { Length: > 0 },
        _ => !moved.Files.Contains(file.Path),
    };

    /// <summary>The own code of each declaration of one side of <paramref name="files"/>, that of all its parts together, by its id.</summary>
    private static Dictionary<string, OwnCode> Codes(IReadOnlyList<CodeComparedSides> files, Func<CodeComparedSides, FileExtract?> side)
    {
        var codes = new Dictionary<string, OwnCode>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            if (file.Alike || side(file) is not { Codes: { } own } extract)
            {
                continue;
            }

            var kinds = extract.Nodes.DistinctBy(node => node.Id).ToDictionary(node => node.Id, node => node.Kind);

            foreach (var (id, code) in own)
            {
                Work.Step();
                var kind = kinds.GetValueOrDefault(id);

                if (kind is not null && !CodeNodeKinds.Declarations.Contains(kind, StringComparer.Ordinal))
                {
                    continue;
                }

                if (!codes.TryGetValue(id.Whole(), out var held))
                {
                    codes[id.Whole()] = held = new OwnCode(file.Path, kind, new HashSet<string>(StringComparer.Ordinal));
                }

                held.Pieces.UnionWith(CodeOwnCode.Pieces(code));
            }
        }

        return codes;
    }

    /// <summary>
    /// What moved as it was, of code named by where it stands: each declaration at a file's top that one side alone holds by its
    /// id, with all it declares, and that the other holds by another - of the same language, name and code - and each file one
    /// side alone holds whose code outside its declarations the other holds at another path.
    /// </summary>
    private static Moves Moved(IReadOnlyList<CodeComparedSides> files, Dictionary<string, OwnCode> was, Dictionary<string, OwnCode> made)
    {
        var moves = new Moves();
        var gone = new Dictionary<string, Queue<Whole>>(StringComparer.Ordinal);
        var outside = new Dictionary<(string?, string?), Queue<string>>();

        foreach (var file in files.Where(file => file is { Built: true, Alike: false, Then: not null }))
        {
            foreach (var top in Tops(file, file.Then!, made))
            {
                (gone.TryGetValue(top.Key, out var alike) ? alike : gone[top.Key] = new()).Enqueue(top);
            }

            if (file.Now is null)
            {
                (outside.TryGetValue((file.Language, file.Then!.CodeOutside), out var alike) ? alike : outside[(file.Language, file.Then.CodeOutside)] = new()).Enqueue(file.Path);
            }
        }

        foreach (var file in files.Where(file => file is { Built: true, Alike: false, Now: not null }))
        {
            foreach (var top in Tops(file, file.Now!, was))
            {
                if (gone.TryGetValue(top.Key, out var alike) && alike.TryDequeue(out var from))
                {
                    foreach (var (old, id) in from.Ids.Zip(top.Ids))
                    {
                        Work.Step();
                        moves.Pair(old, id);
                    }
                }
            }

            if (file.Then is null && outside.TryGetValue((file.Language, file.Now!.CodeOutside), out var same) && same.TryDequeue(out var path))
            {
                moves.Files.Add(path);
                moves.Files.Add(file.Path);
                moves.Pair(CodeGraphIds.FileId(path), CodeGraphIds.FileId(file.Path));
            }
        }

        return moves;
    }

    /// <summary>Each declaration at the top of <paramref name="file"/>'s side <paramref name="extract"/> that <paramref name="other"/>, the other side's, does not hold, whole.</summary>
    private static IEnumerable<Whole> Tops(CodeComparedSides file, FileExtract extract, Dictionary<string, OwnCode> other)
    {
        var nodes = CodebaseGraphChanges.Declared(extract).DistinctBy(node => node.Id).ToList();
        var ids = nodes.Select(node => node.Id).ToHashSet();
        var held = nodes.Where(node => node.Parent is { } parent && ids.Contains(parent)).ToLookup(node => node.Parent!);
        var made = new Dictionary<QualifiedName, Whole>();

        foreach (var top in nodes.Where(node => !(node.Parent is { } parent && ids.Contains(parent)) && !other.ContainsKey(node.Id.Whole())))
        {
            // Each after all it declares.
            foreach (var node in Walk.Visit([top], node => node.Id, node => held[node.Id]).Reverse().ToList())
            {
                Work.Step();
                var inner = held[node.Id].Where(one => made.ContainsKey(one.Id)).Select(one => made[one.Id]).OrderBy(one => one.Key, StringComparer.Ordinal).ToList();
                var name = file.Named ? node.Name : node.Id.Whole().Replace(file.Path, string.Empty, StringComparison.Ordinal);
                var key = CodeOwnCode.Piece(CodeOwnCode.Says, [file.Language ?? string.Empty, node.Kind, name, extract.Codes?.GetValueOrDefault(node.Id) ?? string.Empty, .. inner.Select(one => one.Key)]);
                made[node.Id] = new Whole(key, node.Id.Whole(), inner);
            }

            yield return made[top.Id];
        }
    }

    /// <summary>One declaration of one side: the file a change of it is said at, its kind - null where only a condition no build is known to meet holds it - and the pieces of its own code.</summary>
    private sealed record OwnCode(string Path, string? Kind, HashSet<string> Pieces);

    /// <summary>A declaration with all it declares: what it is told alike by, and the ids of all of it, the outer first.</summary>
    private sealed record Whole(string Key, string Id, IReadOnlyList<Whole> Inner)
    {
        public IEnumerable<string> Ids => Walk.Visit([this], one => one.Id, one => one.Inner, comparer: StringComparer.Ordinal).Select(one => one.Id);
    }

    /// <summary>What moved as it was, each by both its ids.</summary>
    private sealed class Moves
    {
        private readonly Dictionary<string, string> _now = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _was = new(StringComparer.Ordinal);

        /// <summary>The files whose code moved whole: where it stood, and where it stands.</summary>
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);

        public void Pair(string was, string now) => (_now[was], _was[now]) = (now, was);

        /// <summary>The id now of what had the id <paramref name="was"/>.</summary>
        public string Now(string was) => _now.GetValueOrDefault(was, was);

        /// <summary>The id then of what has the id <paramref name="now"/>.</summary>
        public string Was(string now) => _was.GetValueOrDefault(now, now);
    }
}
