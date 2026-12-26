using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the resolver keeps of a tree's Dart files between binds, so a change is followed without the extract of every file read
/// again: of each what it shows, what it imports and the types it declares, true of the blob it names and of no other, whatever
/// tree or bind wrote it.
/// </summary>
/// <param name="Schema">The version of this shape and of what is read into it.</param>
/// <param name="Files">What is kept of each file, by its path.</param>
/// <param name="Unlisted">Each file of the tree the graph does not link that a binding read, by its path: one a generator writes and git ignores.</param>
internal sealed record DartTreeIndex(int Schema, IReadOnlyDictionary<string, DartFileFacts> Files, IReadOnlyDictionary<string, DartUnlistedFile> Unlisted) : ICodeGraphResolvedRecord
{
    /// <summary>What the record is called where it does not read.</summary>
    internal const string What = "the Dart resolver's record of a tree's files";

    /// <summary>The schema this build writes, and alone reads.</summary>
    internal const int CurrentSchema = 3;

    /// <summary>An index of nothing.</summary>
    internal static DartTreeIndex None { get; } = new(CurrentSchema, new Dictionary<string, DartFileFacts>(StringComparer.Ordinal), new Dictionary<string, DartUnlistedFile>(StringComparer.Ordinal));

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Files is null || Unlisted is null || Unlisted.Values.Any(file => file is null) || Files.Values.Any(file => file is null || string.IsNullOrEmpty(file.Blob) || file.Shows is null || file.Imports is null || file.Exports is null || file.Types is null) ? "it holds a file of no blob, or one it keeps nothing of"
            : null);
}

/// <summary>A file the graph does not link, as a binding read it: read again where it stands otherwise, and never else.</summary>
/// <param name="Standing">How it stood; null where it did not.</param>
/// <param name="Facts">What it showed and imported; null where none was there.</param>
internal sealed record DartUnlistedFile(FileStanding? Standing, DartFileFacts? Facts);

/// <summary>What is kept of a Dart file.</summary>
/// <param name="Blob">The content it is true of.</param>
/// <param name="Shows">The digest of what it shows the files that import it.</param>
/// <param name="Imports">Each address it imports, exports or takes as a part, or is a part of, as it is written.</param>
/// <param name="Exports">Those of <paramref name="Imports"/> it exports.</param>
/// <param name="Part">Whether it is a part of another's library.</param>
/// <param name="Chooses">Whether a condition chooses the file one of its imports or exports names.</param>
/// <param name="Infers">Whether it declares what has no type written, which another file may then see changed where a name of this one is bound otherwise.</param>
/// <param name="Types">Each type it declares, with what it is built on where the file is bound.</param>
/// <param name="Tag">The tag its binding was of when <paramref name="Types"/> was read of it; null where it is not bound.</param>
internal sealed record DartFileFacts(string Blob, string Shows, IReadOnlyList<string> Imports, IReadOnlyList<string> Exports, bool Part, bool Chooses, bool Infers, IReadOnlyList<DartTypeFacts> Types, string? Tag);

/// <summary>A type, as a member of another's is answered through it.</summary>
/// <param name="Id">Its node's id.</param>
/// <param name="Kind">Its kind: <c>class</c>, <c>mixin</c>, <c>enum</c>.</param>
/// <param name="Line">The line it is declared on.</param>
/// <param name="Supers">What it is built on, in the order it names them: each type's id, with how.</param>
/// <param name="Members">Each member of its values it declares.</param>
internal sealed record DartTypeFacts(string Id, string Kind, int Line, IReadOnlyList<DartSuper> Supers, IReadOnlyList<DartMemberFacts> Members);

/// <summary>A type another is built on.</summary>
/// <param name="How">The kind of edge: it extends it, implements it or mixes it in.</param>
/// <param name="Id">Its id.</param>
internal sealed record DartSuper(string How, string Id);

/// <summary>A member of a type's values.</summary>
/// <param name="Name">The name it is found by: a setter's ends with <c>=</c>.</param>
/// <param name="Id">Its node's id.</param>
/// <param name="Runs">Whether it is there to be run: false of an abstract one.</param>
/// <param name="Private">The library that alone sees it; null where any does.</param>
internal sealed record DartMemberFacts(string Name, string Id, bool Runs, string? Private);

/// <summary>
/// What each file's binding is of, as one key: its own whole content, and what every file it imports shows, at any remove - never a
/// function's body of another, which no name of this one is bound by. The files that import each other in a ring are one place of
/// it. Work linear in the files and their imports.
/// </summary>
/// <param name="shows">What a file shows, and the paths it imports; null where no such file is there.</param>
internal sealed class DartKeys(Func<string, (string Shows, IReadOnlyList<string> Imports)?> shows)
{
    /// <summary>The digest of what each file and all it imports show, by its path.</summary>
    private readonly Dictionary<string, string> _whole = new(StringComparer.Ordinal);

    /// <summary>The key of the file at <paramref name="path"/>, whose content is <paramref name="blob"/>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="blob">Its content.</param>
    public string Of(string path, string blob) => FileContentHash.HalfOf(FileContentHash.OfText($"{blob}\n{Whole(path)}"));

    /// <summary>One file as the walk stands in it.</summary>
    private sealed class Step(string path, int order, string shows, IReadOnlyList<string> imports)
    {
        public string Path { get; } = path;

        public int Order { get; } = order;

        public string Shows { get; } = shows;

        public IReadOnlyList<string> Imports { get; } = imports;

        public int Next { get; set; }

        /// <summary>The first file of the walk this one's imports lead back to.</summary>
        public int Low { get; set; } = order;

        public bool Open { get; set; } = true;
    }

    /// <summary>Tarjan's walk, its frames on a stack of its own: each ring of files is told once every file it imports is.</summary>
    private string Whole(string path)
    {
        if (_whole.TryGetValue(path, out var told))
        {
            return told;
        }

        var steps = new Dictionary<string, Step>(StringComparer.Ordinal);
        var open = new Stack<Step>();
        var walk = new Stack<Step>();

        if (!Enter(path))
        {
            return _whole[path];
        }

        while (walk.TryPeek(out var at))
        {
            Work.Step();

            if (at.Next < at.Imports.Count)
            {
                var next = at.Imports[at.Next];

                if (_whole.ContainsKey(next))
                {
                    at.Next++;
                }
                else if (steps.TryGetValue(next, out var seen))
                {
                    at.Low = Math.Min(at.Low, seen.Open ? seen.Low : at.Low);
                    at.Next++;
                }
                else if (!Enter(next))
                {
                    at.Next++;
                }

                continue;
            }

            walk.Pop();

            if (walk.TryPeek(out var from))
            {
                from.Low = Math.Min(from.Low, at.Low);
            }

            if (at.Low == at.Order)
            {
                Ring(at);
            }
        }

        return _whole[path];

        bool Enter(string file)
        {
            if (shows(file) is not { } held)
            {
                // Named and not there: one that comes is another binding.
                _whole[file] = "none";
                return false;
            }

            var step = new Step(file, steps.Count, held.Shows, held.Imports);
            steps[file] = step;
            open.Push(step);
            walk.Push(step);
            return true;
        }

        void Ring(Step last)
        {
            var ring = new List<Step>();

            do
            {
                ring.Add(open.Peek());
                open.Peek().Open = false;
            }
            while (open.Pop() != last);

            var said = new StringBuilder();
            var within = ring.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

            foreach (var file in ring.OrderBy(file => file.Path, StringComparer.Ordinal))
            {
                said.Append(file.Path).Append('\n').Append(file.Shows).Append('\n');
            }

            foreach (var import in ring.SelectMany(file => file.Imports).Where(import => !within.Contains(import)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                said.Append(import).Append('=').Append(_whole[import]).Append('\n');
            }

            var whole = FileContentHash.HalfOf(FileContentHash.OfText(said.ToString()));

            foreach (var file in ring)
            {
                _whole[file.Path] = whole;
            }
        }
    }
}

/// <summary>
/// The types of a tree as a call of a member finds what runs, by the classes the analyzer bound each type's clauses to: Dart finds a
/// member in the type itself, then in its mixins from the last, then in what it extends. What a type declares itself the analyzer
/// says of it; this says what it answers by a member it takes from another - an interface's by one its base declares, its base's by a
/// mixin's - which the analyzer has no question for.
/// </summary>
/// <param name="typeOf">What is kept of a type of the tree, by its id; null of one outside it.</param>
internal sealed class DartAnswers(Func<string, DartTypeFacts?> typeOf)
{
    /// <summary>Each member another type's answers for <paramref name="type"/>, though it declares none: from the one called to the one that runs.</summary>
    /// <param name="type">A type.</param>
    public IEnumerable<(string Called, string Runs)> Of(DartTypeFacts type)
    {
        if (type.Kind is not ("class" or "enum") || type.Supers.All(super => super.How == CodeEdgeKinds.Inherits))
        {
            yield break;
        }

        var said = new HashSet<(string, string)>();
        var own = type.Members.Select(member => member.Name).ToHashSet(StringComparer.Ordinal);
        var chain = Chain(type);

        // The first of each name along the chain that is there to be run, with what declares it.
        var runs = new Dictionary<string, (DartMemberFacts Member, DartTypeFacts In)>(StringComparer.Ordinal);

        foreach (var held in chain)
        {
            foreach (var member in held.Members.Where(member => member.Runs))
            {
                Work.Step();
                runs.TryAdd(member.Name, (member, held));
            }
        }

        // What each type a member runs in is built on: a member of those it answers by its own declaration, which the analyzer says.
        var under = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var held in Under(type.Supers))
        {
            foreach (var called in held.Members.Where(called => !own.Contains(called.Name)))
            {
                Work.Step();

                if (runs.TryGetValue(called.Name, out var run) && run.Member.Id != called.Id && run.Member.Private == called.Private && !Built(run.In).Contains(held.Id) && Before(run.In, held) && said.Add((called.Id, run.Member.Id)))
                {
                    yield return (called.Id, run.Member.Id);
                }
            }
        }

        HashSet<string> Built(DartTypeFacts by)
            => under.TryGetValue(by.Id, out var on) ? on : under[by.Id] = [.. Under(by.Supers).Select(super => super.Id)];

        // A type further along the chain than what runs may be one it hides alone, never one built on it.
        bool Before(DartTypeFacts run, DartTypeFacts called) => !Built(called).Contains(run.Id) || !chain.Contains(called);
    }

    /// <summary>The member named <paramref name="name"/> a value of the type <paramref name="type"/> names is read by, by id: what it takes from the types it is built on, then what an interface of theirs says; null where none of the tree's declares one.</summary>
    /// <param name="type">A type, by id.</param>
    /// <param name="name">A member's name.</param>
    public string? Named(string type, string name)
        => typeOf(type) is not { } of ? null
            : Chain(of).Concat(Under(of.Supers)).SelectMany(held => Work.Each(held.Members)).FirstOrDefault(member => member.Name == name)?.Id;

    /// <summary>What a member of <paramref name="type"/> is found in after the type itself: its mixins from the last, what it extends, and so on up.</summary>
    private List<DartTypeFacts> Chain(DartTypeFacts type)
    {
        var chain = new List<DartTypeFacts>();
        var met = new HashSet<string>(StringComparer.Ordinal) { type.Id };

        for (DartTypeFacts? at = type; at is not null;)
        {
            foreach (var mixed in at.Supers.Where(super => super.How == CodeEdgeKinds.MixesIn).Reverse())
            {
                if (met.Add(mixed.Id) && typeOf(mixed.Id) is { } mixin)
                {
                    chain.Add(mixin);
                }
            }

            at = at.Supers.FirstOrDefault(super => super.How == CodeEdgeKinds.Inherits) is { } extended && met.Add(extended.Id) ? typeOf(extended.Id) : null;

            if (at is not null)
            {
                chain.Add(at);
            }
        }

        return chain;
    }

    /// <summary>Each type of <paramref name="supers"/> and all each is built on, once.</summary>
    private IEnumerable<DartTypeFacts> Under(IEnumerable<DartSuper> supers)
    {
        var met = new HashSet<string>(StringComparer.Ordinal);
        var next = new Stack<string>(supers.Select(super => super.Id));

        while (next.TryPop(out var id))
        {
            Work.Step();

            if (!met.Add(id) || typeOf(id) is not { } type)
            {
                continue;
            }

            yield return type;

            foreach (var super in type.Supers)
            {
                next.Push(super.Id);
            }
        }
    }
}
