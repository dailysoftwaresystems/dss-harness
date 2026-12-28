using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which files a compiler is asked about again where some files of a tree it bound changed: each that changed, and each other
/// whose code may bind otherwise by what one of those shows (<see cref="CSharpSurface"/>). What a file shows is compared,
/// declaration by declaration, with what it showed as it was last bound; where nothing it shows moved, no other file is asked.
/// <para>
/// A name decides no binding here: it says who is asked, and the compiler answers. The pick is only ever too wide:
/// a file is asked where it writes the name of a declaration that moved, or has C# look one up by its own rules; where its
/// last binding is of one that moved; where it declares a type built on, or under, a type of which something moved; where the
/// compiler found it in error; and where a member it names is of a type or a value that itself is written with what moved, at any
/// remove; where a structure may be <c>unmanaged</c> now, or no more, by which a call may take another method, it is asked too where it writes the name of
/// anything written with that structure, at any remove, or is bound to a constructor that is; and where the compiler asks there what a type holds, with no name of it written, and what answers that moved
/// (<see cref="CSharpQuestions"/>, the one table of such questions). A declaration moved too where it writes what it did and a name of it means another thing (<see cref="CSharpMeaning"/>), whatever brought that; where a using directive came or went and each means what it did, none moved. One that only stands in another file now, of the same builds, has the files its last bindings say asked, and none more. And every file that may see the change is asked where no such rule is sure: a type's own head, a delegate, a
/// conversion or an operator, a static constructor, an attribute's class, what a file says of its whole project, a type
/// declared where the compiler looks for its own.
/// </para>
/// </summary>
internal sealed class CSharpReach
{
    private readonly Dictionary<(string Kind, string In, string Name), Moving> _moving = [];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shownBefore = new(StringComparer.Ordinal);
    private readonly List<Moved> _moved = [];
    private readonly HashSet<(string Kind, string In, string Name)> _placed = [];
    private readonly CSharpAttributeClasses _attributes = new();
    private bool _all;

    /// <summary>One file that changed: as it was when it was last bound, and as the compiler reads it now.</summary>
    /// <param name="Path">Its path from the root.</param>
    /// <param name="Was">Its extract as it was last bound; null where it was not there, or no build compiled it.</param>
    /// <param name="Untold">Whether what it was is not told, though it was there: every file that may see it is asked.</param>
    /// <param name="Now">What it shows each build that compiles it now, with what its names mean there, in their order; none where none does.</param>
    /// <param name="Builds">The builds that compile it now (<see cref="ExtractSurface.Builds"/>).</param>
    internal sealed record Moved(string Path, FileExtract? Was, bool Untold, IReadOnlyList<CSharpSurface> Now, IReadOnlyList<string> Builds);

    /// <summary>A file of the tree, or a source no file of it is, as one build's compiler reads it now.</summary>
    /// <param name="Path">Its path from the root; null of a source that is none of the repository's files.</param>
    /// <param name="Surface">What it shows and asks.</param>
    internal sealed record Seen(string? Path, CSharpSurface Surface);

    /// <summary>One declaration that moved: what each part of it showed, and shows.</summary>
    private sealed class Moving
    {
        public List<string> Before { get; } = [];

        public List<string> Now { get; } = [];

        /// <summary>The same with the builds each was shown to and is: alike before and now where the declaration went from a file to another and is what it was.</summary>
        public List<(string Digest, string Builds)> Stood { get; } = [];

        public List<(string Digest, string Builds)> Stands { get; } = [];

        public bool Extends { get; set; }

        /// <summary>Whether what moved of it is no more than what a property or a field is of (<see cref="ExtractSurfaceRow.But"/>), in every file that shows it.</summary>
        public bool TypeAlone { get; set; } = true;
    }

    /// <summary>Compares what each of <paramref name="moved"/> shows with what it showed.</summary>
    /// <param name="moved">The files that changed: their text, or which builds compile them.</param>
    public CSharpReach(IEnumerable<Moved> moved)
    {
        // What each file said, and says, of the type parameters its generics make, and each generic it declared and declares.
        var made = new HashSet<(string In, string Name, string Made)>[] { [], [] };
        var generic = new HashSet<(string In, string Name)>[] { [], [] };

        foreach (var file in moved)
        {
            Work.Step();
            _moved.Add(file);

            if (file.Untold)
            {
                _all = true;
                continue;
            }

            var before = file.Was?.Surface;
            var now = file.Now.Select(surface => surface.Rows).Aggregate((IReadOnlyList<ExtractSurfaceRow>?)null, (held, next) => held is null ? next : ExtractSurface.Joined(held, next)) ?? [];

            foreach (var (row, side) in (before?.Rows ?? []).Select(row => (row, 0)).Concat(now.Select(row => (row, 1))))
            {
                Work.Step();

                if (row.Kind == ExtractSurfaceKinds.Makes)
                {
                    var at = row.Name.IndexOf(' ', StringComparison.Ordinal);
                    made[side].Add((row.In, row.Name[..at], row.Name[at..]));
                }
                else if (row.Kind is ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Member)
                {
                    generic[side].Add((row.In, row.Name));
                }
            }

            foreach (var row in before?.Rows ?? [])
            {
                if (row.Kind == ExtractSurfaceKinds.Type)
                {
                    _shownBefore.Add(row.Whole);
                }
            }

            // A file other builds compile now is another's in each: all it shows moved.
            var alike = before is null || before.Builds.SequenceEqual(file.Builds, StringComparer.Ordinal);
            var was = Grouped(before?.Rows ?? []);
            var extends = file.Now.SelectMany(surface => surface.Declarations).Where(one => one.Extends).Select(one => one.Key).ToHashSet();
            var keys = Grouped(now);
            var gone = new List<ExtractSurfaceRow>();
            var (wasIn, isIn) = (string.Join('\n', before?.Builds ?? []), string.Join('\n', file.Builds));

            foreach (var key in was.Keys.Union(keys.Keys))
            {
                Work.Step();
                var (old, next) = (was.GetValueOrDefault(key) ?? [], keys.GetValueOrDefault(key) ?? []);

                if (key.Kind == ExtractSurfaceKinds.Makes)
                {
                    continue;
                }

                if (alike && old.Select(row => row.Digest).SequenceEqual(next.Select(row => row.Digest), StringComparer.Ordinal))
                {
                    continue;
                }

                var moving = _moving.TryGetValue(key, out var held) ? held : _moving[key] = new Moving();
                moving.Before.AddRange(old.Select(row => row.Digest));
                moving.Now.AddRange(next.Select(row => row.Digest));
                moving.Stood.AddRange(old.Select(row => (row.Digest, wasIn)));
                moving.Stands.AddRange(next.Select(row => (row.Digest, isIn)));
                moving.Extends |= extends.Contains(key);
                moving.TypeAlone &= alike && old.Count == next.Count && old.Zip(next).All(pair => pair.First.But is { } but && but == pair.Second.But);

                // What a structure holds moves nothing bound to it, but where that decides what it may be given for, nor does a class's code, but an attribute's (Files).
                if (key.Kind is not (ExtractSurfaceKinds.Storage or ExtractSurfaceKinds.Code))
                {
                    gone.AddRange(old);
                }
            }

            _ids.UnionWith(IdsAt(file.Was, gone));
        }

        // What a generic makes of what it is given is what each that hands its own type parameter on to it makes, and no name
        // of theirs changes with it: where one that stood makes otherwise, or one that answers another came or went, every file is asked.
        made[0].SymmetricExceptWith(made[1]);
        _all |= made[0].Any(one => one.Made.Contains(CSharpMakers.Answering, StringComparison.Ordinal) || generic[0].Contains((one.In, one.Name)) && generic[1].Contains((one.In, one.Name)));

        // One that went from a file to another, a file given another name or written as two, and is what it was: bound to by what is bound to it alone.
        foreach (var (key, moving) in _moving)
        {
            Work.Step();

            if (moving.Stood.Count == moving.Stands.Count && moving.Stood.CountBy(one => one).ToHashSet().SetEquals(moving.Stands.CountBy(one => one)))
            {
                _placed.Add(key);
            }
        }

        foreach (var key in _placed)
        {
            _moving.Remove(key);
        }

        static Dictionary<(string Kind, string In, string Name), List<ExtractSurfaceRow>> Grouped(IReadOnlyList<ExtractSurfaceRow> rows)
            => Work.Each(rows).GroupBy(row => row.Key).ToDictionary(group => group.Key, group => group.OrderBy(row => row.At).ToList());
    }

    /// <summary>
    /// Whether no other file is asked: nothing any of the files shows moved - or no more than the code of classes built on
    /// others, none of which is an attribute's as <paramref name="compiled"/>, the builds that compile them, say.
    /// </summary>
    /// <param name="compiled">Each build that compiles one of the files, by its compilation.</param>
    /// <param name="pathOf">The path from the root of a tree of theirs; null of one that is no file of the repository's.</param>
    public bool Alone(IReadOnlyList<CSharpCompiled> compiled, Func<SyntaxTree, string?> pathOf)
    {
        if (_all || _placed.Count > 0 || _moving.Keys.Any(key => key.Kind != ExtractSurfaceKinds.Code))
        {
            return false;
        }

        if (_moving.Count == 0)
        {
            return true;
        }

        var paths = _moved.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

        foreach (var compilation in compiled.Select(build => build.Compilation).OfType<CSharpCompilation>())
        {
            foreach (var tree in Work.Each(compilation.SyntaxTrees))
            {
                if (pathOf(tree) is not { } path || !paths.Contains(path))
                {
                    continue;
                }

                var model = compilation.GetSemanticModel(tree);

                foreach (var type in TypesOf(tree))
                {
                    if (model.GetDeclaredSymbol(type) is INamedTypeSymbol declared && _attributes.Holds(declared) && _moving.ContainsKey(KeyOf(ExtractSurfaceKinds.Code, CSharpSurface.WholeOf(declared))))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The files asked again beside those that changed, among <paramref name="files"/>; null where every one is.
    /// </summary>
    /// <param name="compiled">Each build of each project that may see the change.</param>
    /// <param name="seen">Each source those builds compile, as each reads it.</param>
    /// <param name="files">The files of the repository's those projects compile.</param>
    /// <param name="meeting">Of those, the files of the builds whose compiler reads what a file that changed declares: a file of another left in error is so by nothing the change can mend.</param>
    /// <param name="held">The extract each holds of its last binding; asked by several threads at once.</param>
    /// <param name="pathOf">The path from the root of a tree of <paramref name="compiled"/>; null of one that is no file of the repository's.</param>
    /// <param name="cancellationToken">Stops it between two files whose extracts are read.</param>
    /// <param name="saying">
    /// The files whose last binding says one of those keys (<see cref="LinkKeyHash.Bound"/>), as what is kept beside the extracts holds them, so that no other's extract is read; null, or answering null, where nothing tells,
    /// and each is read.
    /// </param>
    public HashSet<string>? Files(IReadOnlyList<CSharpCompiled> compiled, IReadOnlyList<Seen> seen, IReadOnlyCollection<string> files, IReadOnlySet<string> meeting, Func<string, FileExtract?> held, Func<SyntaxTree, string?> pathOf, CancellationToken cancellationToken, Func<IReadOnlyCollection<uint>, IReadOnlySet<string>?>? saying = null)
    {
        if (_all)
        {
            return null;
        }

        var changed = _moved.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);

        // What stands in files that did not change, by which a part come or gone is told from a type or a namespace come or gone.
        var standing = new HashSet<(string Kind, string In, string Name)>();
        var parts = new HashSet<string>(StringComparer.Ordinal);
        var declaring = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var (path, surface) in seen)
        {
            foreach (var one in surface.Declarations)
            {
                Work.Step();

                if (one.Kind == ExtractSurfaceKinds.Type && path is not null)
                {
                    (declaring.TryGetValue(Whole(one.In, one.Name), out var its) ? its : declaring[Whole(one.In, one.Name)] = new HashSet<string>(StringComparer.Ordinal)).Add(path);
                }

                if (one.Kind is ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Head or ExtractSurfaceKinds.Space && (path is null || !changed.Contains(path)))
                {
                    standing.Add(one.Key);

                    if (path is not null && one.Kind != ExtractSurfaceKinds.Space && _moving.ContainsKey(one.Key))
                    {
                        parts.Add(path);
                    }
                }
            }
        }

        // What each part of a type that moved shows where it did not, by its last binding: one that tells none leaves the type's own come to stand otherwise.
        var stood = parts.SelectMany(path => Work.Each(held(path)?.Surface?.Rows ?? [])).Where(row => _moving.ContainsKey(row.Key)).ToLookup(row => row.Key, row => row.Digest);
        var types = TypesOf(compiled);

        // What an alias stands for is written by another name: a member may be named as its type is, with no word of the type's saying so.
        var aliased = seen.SelectMany(one => one.Surface.Aliases.Values).SelectMany(names => names).ToHashSet(StringComparer.Ordinal);
        var kin = new Kin(types);
        HashSet<string>? everywhere = null;
        var told = new HashSet<string>(StringComparer.Ordinal);
        (HashSet<string> Any, HashSet<string> Told)? words = null;
        HashSet<string>? elsewhere = null;
        var walk = new Walk(seen, whole => Holders(types.GetValueOrDefault(whole), whole), Saying, Hidden);
        var putting = new Dictionary<string, CSharpQuestions>(StringComparer.Ordinal);
        var touched = new HashSet<string>(StringComparer.Ordinal);
        var making = new HashSet<string>(StringComparer.Ordinal);
        var shared = false;

        foreach (var (key, moving) in _moving)
        {
            Work.Step();
            var (kind, within, name) = key;

            if (kind == ExtractSurfaceKinds.Project)
            {
                return null;
            }

            if (kind == ExtractSurfaceKinds.Space)
            {
                if (!standing.Contains(key) && (moving.Before.Count == 0 || moving.Now.Count == 0))
                {
                    walk.Type(name);
                }

                continue;
            }

            var type = kind == ExtractSurfaceKinds.Member ? CSharpSurface.Outer(within) : Whole(within, name);
            var (before, now) = (Stood(type), Stands(type));

            // A type the compiler may look for by itself, by where it is declared.
            if (type.StartsWith("System.", StringComparison.Ordinal) || type.StartsWith("Microsoft.", StringComparison.Ordinal))
            {
                return null;
            }

            if (kind == ExtractSurfaceKinds.Storage)
            {
                if (before && now)
                {
                    walk.Holds(type);
                }

                continue;
            }

            touched.Add(type);

            if (before && now && (types.GetValueOrDefault(type)?.Any(_attributes.Holds) ?? false))
            {
                return null;
            }

            switch (kind)
            {
                case ExtractSurfaceKinds.Code:
                    break;

                case ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Head when before && now:
                    if (!moving.Before.Union(stood[key]).ToHashSet(StringComparer.Ordinal).SetEquals(moving.Now.Union(stood[key])))
                    {
                        return null;
                    }

                    // A part of it moved from a file to another: what names it is bound to where it is declared now.
                    walk.Type(CSharpSurface.Simple(name));
                    break;

                case ExtractSurfaceKinds.Type:
                    walk.Type(CSharpSurface.Simple(name), within);
                    break;

                case ExtractSurfaceKinds.Head:
                    shared = true;
                    break;

                // A member of a type that came is met by the type's name alone, and one of a type gone by what was bound to it -
                // but an extension's, which is met on a value of another type.
                case ExtractSurfaceKinds.Member when (before && now) || moving.Extends:
                    if (!walk.Member(within, name, extends: moving.Extends, bound: before && now && !moving.Extends && moving.TypeAlone && !aliased.Contains(name) && IsFoundWhereItWas(types.GetValueOrDefault(type), name), bare: types.GetValueOrDefault(type)?.Any(one => one.GetMembers(name).Any(member => member.IsStatic)) != false, stood: moving.Before.Count == 0))
                    {
                        return null;
                    }

                    break;

                // One a collection is made by, gone with its type: an extension's was met on a value of another, and by no name.
                case ExtractSurfaceKinds.Member when before && CSharpSurface.IsCollectingExtended(name):
                    walk.Answers(within, name);
                    break;
            }
        }

        // What a constructor answers of a type, one of its members of another name may.
        foreach (var type in Hiding(types))
        {
            walk.Member(type, CSharpSurface.Constructor, extends: false);
        }

        foreach (var type in Ringed(types))
        {
            walk.Holds(type);
        }

        if (!walk.Run())
        {
            return null;
        }

        touched.UnionWith(walk.Touched);
        making.UnionWith(walk.Making);

        foreach (var path in making.SelectMany(type => declaring.GetValueOrDefault(type) ?? []).ToHashSet(StringComparer.Ordinal))
        {
            _ids.UnionWith(IdsOf(held(path), making));
        }

        foreach (var file in _moved)
        {
            _ids.UnionWith(IdsOf(file.Was, making));
        }

        shared |= _moved.Any(file => file.Was?.Nodes.Any(node => node.SubKind == CodeSubKinds.Fixture) == true);

        // What each name has asked by whatever file writes it: a declaration of the sources', and, where a constructor moved, a library's.
        if (walk.Answered != CSharpQuestions.None)
        {
            foreach (var (name, put) in seen.SelectMany(one => one.Surface.Putting).Concat(walk.Answered.HasFlag(CSharpQuestions.New) ? CSharpLibraryQuestions.Of(compiled.Select(build => build.Compilation).OfType<CSharpCompilation>()) : []))
            {
                Work.Step();
                putting[name] = putting.GetValueOrDefault(name) | put;
            }
        }

        var collects = walk.Answered.HasFlag(CSharpQuestions.Params) && MayBe(types, walk, static symbol => symbol.AllInterfaces.Any(on => on.SpecialType is SpecialType.System_Collections_IEnumerable));
        var handles = walk.Answered.HasFlag(CSharpQuestions.Handled) && MayBe(types, walk, static symbol => symbol.GetAttributes().Any(marked => marked.AttributeClass?.Name == "InterpolatedStringHandlerAttribute"));
        var inferring = Putters(CSharpQuestions.New);
        var written = Putters(CSharpQuestions.NewOfWritten);
        var listing = Putters(CSharpQuestions.Params);

        // The names of what only stands in another file now: the compiler's bindings say who is bound to it, but of a text and of a file that is not C#'s own.
        var placed = _placed.SelectMany(key => CSharpSurface.AttributeNames(CSharpSurface.Simple(key.Name))).ToHashSet(StringComparer.Ordinal);

        // A member found where it was, whatever writes its name, is asked of the files its last bindings say - but one a text names, which
        // no binding says, one in code tried for several types, of which the binding taken alone is said, and one read for a compiler that is not C#'s own reading of the file.
        bool Names(string? path, CSharpSurface surface)
            => Shares(surface.Written, walk.Asked) || Answered(surface) || Unread(path, surface)
                || Shares(path?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == true ? surface.Texts : surface.Written, placed)
                || (walk.Bound.Count > 0 && (path?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == true ? Shares(surface.Texts, walk.Bound) || Shares(surface.Tried, walk.Bound) || Shares(surface.TriedAlone, walk.Bare) : Shares(surface.Written, walk.Bound)));

        // Whether a question put in the file is one what moved answers: of a type had there by a name written with it, where the question is of one had so.
        bool Answered(CSharpSurface surface)
            => (walk.Answered.HasFlag(CSharpQuestions.Made) && surface.Puts.HasFlag(CSharpQuestions.Made))
                || (handles && surface.Puts.HasFlag(CSharpQuestions.Handled))
                || (collects && (listing.Contains(string.Empty) || Puts(surface, CSharpQuestions.Params, listing)))
                || (walk.Answered.HasFlag(CSharpQuestions.Collection) && collects && surface.Puts.HasFlag(CSharpQuestions.Collection) && Shares(surface.Written, walk.Given))
                || (walk.Answered.HasFlag(CSharpQuestions.NewOfWritten) && Puts(surface, CSharpQuestions.NewOfWritten, written) && Shares(surface.Written, walk.Kin));

        // Whether it may put the question of a type inferred of a value of one had so: the names say it of most files where a method of a common name puts it, so the compiler is asked of each (Inferring).
        bool MayInfer(CSharpSurface surface) => walk.Answered.HasFlag(CSharpQuestions.New) && Puts(surface, CSharpQuestions.New, inferring) && Shares(surface.Written, walk.Given);

        // By a call of what it alone declares, or by a name of one any file may call.
        static bool Puts(CSharpSurface surface, CSharpQuestions question, HashSet<string> putters) => surface.Puts.HasFlag(question) || Shares(surface.Written, putters);

        HashSet<string> Putters(CSharpQuestions question) => putting.Where(each => each.Value.HasFlag(question)).Select(each => each.Key).ToHashSet(StringComparer.Ordinal);

        // A collection expression makes a type by the method its own attribute names, whatever that is: met as the one it is by default.
        if (seen.Any(one => Shares(one.Surface.Builders, walk.Asked) || Work.Each(one.Surface.Builders).Any(walk.Looked.ContainsKey)))
        {
            walk.Asked.Add(CSharpSurface.Builder);
        }

        var asked = Related(types, kin, touched, seen, held, Telling, cancellationToken).Concat(_placed.Where(key => key.Kind == ExtractSurfaceKinds.Type).Select(key => Whole(key.In, key.Name)))
            .SelectMany(type => declaring.GetValueOrDefault(type) ?? []).ToHashSet(StringComparer.Ordinal);

        foreach (var (path, surface) in seen)
        {
            Work.Step();

            if (path is not null && !asked.Contains(path) && Names(path, surface))
            {
                asked.Add(path);
            }
        }

        asked.UnionWith(Inferring());
        asked.UnionWith(Touched());

        if (walk.Compared.Count > 0)
        {
            asked.UnionWith(Holding(types, kin.Below(walk.Compared)).SelectMany(type => declaring.GetValueOrDefault(type) ?? []));
        }

        // What a Razor file sets on a component by a name's text is of a parameter no word of it names, and no binding holds one that comes: each that uses the component is asked.
        var components = Components();

        // The last binding of every other file that may say one of those is read from the disk to be asked, so they are read side by side.
        var telling = Telling(Work.Each(walk.Asked).Select(name => LinkKeyHash.Bound(ExtractBoundToKind.Name, name)).Concat(Work.Each(_ids.Concat(components)).Select(id => LinkKeyHash.Bound(ExtractBoundToKind.Id, id)))
            .Append(LinkKeyHash.Bound(ExtractBoundToKind.InError)).Concat(shared ? [LinkKeyHash.Bound(ExtractBoundToKind.Fixture)] : []));
        List<string> rest = [.. (telling is null ? files : Work.Each(files).Where(telling.Contains)).Where(path => !asked.Contains(path))];
        var met = SideBySide.Each(rest, path => held(path) is not { } extract || Meets(extract, meeting.Contains(path), walk.Asked, shared) || (components.Count > 0 && CSharpRazor.Is(path) && Uses(extract, components)), cancellationToken);
        asked.UnionWith(rest.Where((_, at) => met[at]));
        return asked;

        // The files whose last binding may say one of the keys: those kept as saying it, those of which nothing says what they say, and those that changed, whose extract is no more the one that is kept.
        IReadOnlySet<string>? Telling(IEnumerable<uint> keys) => saying?.Invoke([.. keys.Append(LinkKeyHash.Bound(ExtractBoundToKind.Untold))]) is { } those ? those.Union(changed, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal) : null;

        // The ids of each type a parameter of which moved and stands (CSharpRazorParameters), and of each built on one: one gone, or a parameter no more, is held by the binding of each file that set it.
        HashSet<string> Components()
        {
            var setting = _moving.Keys.Where(key => key.Kind == ExtractSurfaceKinds.Member).Select(key => (Type: CSharpSurface.Outer(key.In), key.Name))
                .Where(member => types.GetValueOrDefault(member.Type)?.Any(type => type.GetMembers(member.Name).OfType<IPropertySymbol>().Any(CSharpRazorParameters.Is)) == true).Select(member => member.Type).ToHashSet(StringComparer.Ordinal);

            if (setting.Count == 0)
            {
                return setting;
            }

            var those = kin.Below(setting);
            return [.. those.SelectMany(type => declaring.GetValueOrDefault(type) ?? []).Distinct(StringComparer.Ordinal).Select(held).Concat(_moved.Select(file => file.Was)).SelectMany(extract => IdsOf(extract, those))];
        }

        // Whether the file may name one of the members looked up by their types where the compiler does not say what the name is bound to: read for another than C#'s own reading of the file, or by a text that says one of those types too,
        // as a data source's does, which a test framework finds whoever may name it in code.
        bool Unread(string? path, CSharpSurface surface)
        {
            if (path?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) != true && walk.Looked.Count > 0 && Work.Each(surface.Written).Any(walk.Looked.ContainsKey))
            {
                return true;
            }

            // Parted once: a word of a type that may be said by another name is met by itself, and any other by a file that says one of the types.
            words ??= (walk.Worded.Where(one => !one.Value.All(IsSaidByName)).Select(one => one.Key).ToHashSet(StringComparer.Ordinal), walk.Worded.Where(one => one.Value.All(IsSaidByName)).Select(one => one.Key).ToHashSet(StringComparer.Ordinal));
            return Shares(surface.Texts, words.Value.Any) || (walk.Says(surface) && Shares(surface.Texts, words.Value.Told));
        }

        // The files that may put the question of a type inferred, and are not proven to put it of none of those had so (CSharpUninferred), each read side by side: one that has a method of its own that puts it, whose name is told
        // of no file, and one that may call one with no word of it, among them.
        IEnumerable<string> Inferring()
        {
            var untold = inferring.Where(name => !CSharpUninferred.IsTold(name)).ToHashSet(StringComparer.Ordinal);
            var may = seen.Where(one => one.Path is not null && !asked.Contains(one.Path) && MayInfer(one.Surface)).ToList();
            var open = may.Where(one => one.Surface.Puts.HasFlag(CSharpQuestions.New) || Shares(one.Surface.Written, untold)).Select(one => one.Path!).ToHashSet(StringComparer.Ordinal);
            return open.Concat(Unproven([.. may.Select(one => one.Path!).Where(path => !open.Contains(path))], new CSharpUninferred(inferring, walk.Kin, walk.Given).Is));
        }

        // Those of the files of which some build's reading is not proven, or no build has one.
        IEnumerable<string> Unproven(HashSet<string> paths, Func<CSharpCompilation, SyntaxTree, CancellationToken, bool> proves)
        {
            List<(CSharpCompilation Compilation, SyntaxTree Tree, string Path)> trees = [.. compiled.Select(build => build.Compilation).OfType<CSharpCompilation>()
                .SelectMany(compilation => compilation.SyntaxTrees.Select(tree => (compilation, tree, Path: pathOf(tree)))).Where(one => one.Path is not null && paths.Contains(one.Path)).Select(one => (one.compilation, one.tree, one.Path!))];
            var proven = SideBySide.Each(trees, one => proves(one.Compilation, one.Tree, cancellationToken), cancellationToken);
            return paths.Except(trees.Select(one => one.Path), StringComparer.Ordinal).Concat(trees.Where((_, at) => !proven[at]).Select(one => one.Path));
        }

        // The files that write one of those names and are not proven to be bound as they were (CSharpUntouched), each read side by side.
        IEnumerable<string> Touched()
        {
            if (walk.Worded.Count == 0)
            {
                return [];
            }

            var names = walk.Looked.Keys.ToHashSet(StringComparer.Ordinal);
            var worded = walk.Worded.Keys.ToHashSet(StringComparer.Ordinal);
            var writing = seen.Where(one => one.Path is not null && !asked.Contains(one.Path) && (one.Surface.Cites || Shares(one.Surface.Written, worded))).Select(one => one.Path!).ToHashSet(StringComparer.Ordinal);
            return Unproven(writing, Untouched(names, worded, kin.Below(walk.Looked.Values.SelectMany(on => on)), types).Is);
        }

        // The names a file writes to say a member, or a type, of the type by it: its own, and that of each type built on it. Only those not told before are answered, for the walk holds the names of every type it comes to as one set, and so
        // each type is looked at once however many it comes to: a file that says another of them is asked too, and none is missed. Null where one may be said with none of them (IsSaidByName). One gone is said by its own name alone:
        // where another was built on it, that one stands otherwise and every file is asked.
        IEnumerable<string>? Saying(string type) => IsSaidByName(type) ? kin.Come(type, told).Select(SimpleOf) : null;

        // Whether a member of it is said by its name or by one of a type built on it alone: not one an alias, or a using directive of the whole project, stands for - and no namespace's.
        bool IsSaidByName(string type)
        {
            if (!IsType(type))
            {
                return false;
            }

            elsewhere ??= kin.Above(types.Keys.Where(IsSaidElsewhere));
            return !elsewhere.Contains(type) && !IsSaidElsewhere(type);
        }

        // Whether it is a type of the sources, now or before, and no namespace.
        bool IsType(string whole) => types.ContainsKey(whole) || _shownBefore.Contains(whole);

        // Whether an alias, or a using directive of a whole project, stands for the type's name.
        bool IsSaidElsewhere(string type)
        {
            everywhere ??= seen.Where(one => one.Surface.Declarations.Any(each => each.Kind == ExtractSurfaceKinds.Project)).SelectMany(one => one.Surface.UsingNames).ToHashSet(StringComparer.Ordinal);
            return aliased.Contains(SimpleOf(type)) || everywhere.Contains(SimpleOf(type));
        }

        // Whether each member of the name the type has is private: no code out of the type's own files is bound to it, or was, where it stood as it stands.
        bool Hidden(string type, string name)
            => types.GetValueOrDefault(type)?.SelectMany(one => one.GetMembers(name)).ToList() is { Count: > 0 } members && members.All(member => member.DeclaredAccessibility == Accessibility.Private);

        bool Stood(string type) => _shownBefore.Contains(type) || standing.Contains(KeyOf(ExtractSurfaceKinds.Type, type));

        bool Stands(string type) => declaring.ContainsKey(type) || standing.Contains(KeyOf(ExtractSurfaceKinds.Type, type));
    }

    /// <summary>Whether the last binding of <paramref name="extract"/>'s file may be another now: it is of a declaration that moved, names one found by a text (<paramref name="asked"/>), uses a test framework's collection where one may have moved (<paramref name="shared"/>), or was in error where its compiler reads the change (<paramref name="reads"/>).</summary>
    private bool Meets(FileExtract extract, bool reads, IReadOnlySet<string> asked, bool shared)
    {
        return ExtractBoundTo.Of(extract).Any(said => said.Kind switch
        {
            ExtractBoundToKind.InError => reads,
            ExtractBoundToKind.Fixture => shared,
            ExtractBoundToKind.Name => asked.Contains(said.Text),
            ExtractBoundToKind.Id => _ids.Contains(said.Text),
            _ => false,
        });
    }

    /// <summary>Whether the last binding of <paramref name="extract"/>'s file is of one of <paramref name="ids"/>.</summary>
    private static bool Uses(FileExtract extract, HashSet<string> ids)
        => Work.Each(extract.References).SelectMany(ExtractBoundTo.IdsOf).Any(ids.Contains);

    /// <summary>
    /// The types related to one of <paramref name="touched"/> by what they are built on: each built on one of them, at any
    /// remove, and each type any of those is built on - whose members answer an interface's for it -; and of a type gone, what
    /// it was built on, as its last binding says.
    /// </summary>
    private HashSet<string> Related(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types, Kin kin, HashSet<string> touched, IReadOnlyList<Seen> seen, Func<string, FileExtract?> held, Func<IEnumerable<uint>, IReadOnlySet<string>?> telling, CancellationToken cancellationToken)
    {
        var related = kin.Below(touched);
        var gone = GoneOn();

        if (gone.Count > 0)
        {
            var told = telling(Work.Each(gone).Select(id => LinkKeyHash.Bound(ExtractBoundToKind.Type, id)));

            foreach (var those in SideBySide.Each([.. seen.Select(one => one.Path).OfType<string>().Distinct(StringComparer.Ordinal).Where(path => told?.Contains(path) != false)], OnGone, cancellationToken))
            {
                related.UnionWith(those);
            }
        }

        return kin.Above(related);

        // The types the file at a path declares that a type gone was built on.
        List<string> OnGone(string path)
        {
            if (held(path) is not { Surface: { } surface } extract)
            {
                return [];
            }

            var on = ExtractBoundTo.TypesOf(extract).Where(place => gone.Contains(place.Id)).Select(place => place.At).ToHashSet();
            return [.. Work.Each(surface.Rows).Where(row => row.Kind == ExtractSurfaceKinds.Type && on.Contains(row.At)).Select(row => row.Whole)];
        }

        // The ids of what each type gone was built on.
        HashSet<string> GoneOn()
        {
            var on = new HashSet<string>(StringComparer.Ordinal);

            foreach (var was in _moved.Select(file => file.Was).OfType<FileExtract>())
            {
                var those = IdsAt(was, [.. (was.Surface?.Rows ?? []).Where(row => row.Kind == ExtractSurfaceKinds.Type && !types.ContainsKey(row.Whole))]).ToHashSet(StringComparer.Ordinal);

                foreach (var reference in those.Count == 0 ? [] : was.References)
                {
                    Work.Step();

                    if (reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements && those.Contains(reference.From.Whole()))
                    {
                        on.UnionWith(reference.Targets ?? []);
                    }
                }
            }

            return on;
        }
    }

    /// <summary>What each type of the sources is built on, and what is built on it.</summary>
    private sealed class Kin
    {
        private readonly Dictionary<string, HashSet<string>> _up = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _down = new(StringComparer.Ordinal);

        /// <summary>Reads what <paramref name="types"/>, each type of the sources by its whole name, are built on.</summary>
        public Kin(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types)
        {
            foreach (var (whole, symbols) in types)
            {
                foreach (var on in symbols.SelectMany(symbol => symbol.Interfaces.Append(symbol.BaseType)).OfType<INamedTypeSymbol>().Where(on => !CSharpBinder.Outside(on.OriginalDefinition)))
                {
                    Work.Step();
                    var name = CSharpSurface.WholeOf(on);
                    (_up.TryGetValue(whole, out var those) ? those : _up[whole] = new HashSet<string>(StringComparer.Ordinal)).Add(name);
                    (_down.TryGetValue(name, out var its) ? its : _down[name] = new HashSet<string>(StringComparer.Ordinal)).Add(whole);
                }
            }
        }

        /// <summary><paramref name="types"/> with each type built on one of them, at any remove.</summary>
        public HashSet<string> Below(IEnumerable<string> types) => Widened(types, _down);

        /// <summary><paramref name="type"/> and each type built on it, at any remove, that <paramref name="met"/> does not hold yet, and holds from now on: each type is come to once, however many are asked of.</summary>
        public List<string> Come(string type, HashSet<string> met)
        {
            var come = new List<string>();
            var open = new Stack<string>([type]);

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (!met.Add(at))
                {
                    continue;
                }

                come.Add(at);

                foreach (var other in _down.GetValueOrDefault(at) ?? [])
                {
                    open.Push(other);
                }
            }

            return come;
        }

        /// <summary><paramref name="types"/> with each type one of them is built on, at any remove.</summary>
        public HashSet<string> Above(IEnumerable<string> types) => Widened(types, _up);

        private static HashSet<string> Widened(IEnumerable<string> types, Dictionary<string, HashSet<string>> next)
        {
            var reached = new HashSet<string>(types, StringComparer.Ordinal);
            var open = new Queue<string>(reached);

            while (open.TryDequeue(out var at))
            {
                foreach (var other in next.GetValueOrDefault(at) ?? [])
                {
                    Work.Step();

                    if (reached.Add(other))
                    {
                        open.Enqueue(other);
                    }
                }
            }

            return reached;
        }
    }

    /// <summary>The records and the structures that hold a value of one of <paramref name="below"/>, or one with a part of it (<see cref="CSharpBases.PartsOf"/>): what their compiler makes of them runs its <c>Equals</c>, its <c>GetHashCode</c> and its <c>ToString</c>.</summary>
    private static HashSet<string> Holding(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types, HashSet<string> below)
    {
        var holding = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (whole, symbols) in types)
        {
            foreach (var symbol in symbols.Where(symbol => symbol.IsRecord || symbol.TypeKind == TypeKind.Struct))
            {
                var open = new Stack<ITypeSymbol>(symbol.GetMembers().Where(member => !member.IsStatic).Select(member => (member as IFieldSymbol)?.Type ?? (member as IPropertySymbol)?.Type).OfType<ITypeSymbol>());

                while (open.TryPop(out var at))
                {
                    Work.Step();

                    if (CSharpBases.PartsOf(at) is { } parts)
                    {
                        foreach (var part in parts)
                        {
                            open.Push(part);
                        }
                    }
                    else if (at is INamedTypeSymbol of && below.Contains(CSharpSurface.WholeOf(of)))
                    {
                        holding.Add(whole);
                    }
                }
            }
        }

        return holding;
    }

    /// <summary>Whether a file's <paramref name="own"/> names hold one of <paramref name="names"/>, in steps of the fewer of them.</summary>
    private static bool Shares(IReadOnlySet<string> own, IReadOnlySet<string> names)
    {
        var (fewer, more) = own.Count < names.Count ? (own, names) : (names, own);
        return Work.Each(fewer).Any(more.Contains);
    }

    /// <summary>What proves a file that writes one of <paramref name="names"/> untouched, each a member's looked up on one of <paramref name="below"/>.</summary>
    private static CSharpUntouched Untouched(IReadOnlySet<string> names, IReadOnlySet<string> worded, HashSet<string> below, IReadOnlyDictionary<string, List<INamedTypeSymbol>> types)
    {
        var kin = new HashSet<string>(StringComparer.Ordinal);

        // A value of an interface has the members of an object, though it is built on none.
        var outside = new HashSet<string>(StringComparer.Ordinal) { "System.Object" };
        var open = new Stack<INamedTypeSymbol>(below.SelectMany(type => types.GetValueOrDefault(type) ?? []));
        var met = new HashSet<INamedTypeSymbol>(open, SymbolEqualityComparer.Default);

        while (open.TryPop(out var at))
        {
            if (CSharpBinder.Outside(at))
            {
                outside.Add(at.GetDocumentationCommentId()?[2..] ?? string.Empty);
            }
            else
            {
                kin.Add(CSharpSurface.WholeOf(at));
            }

            foreach (var on in at.Interfaces.Append(at.BaseType).OfType<INamedTypeSymbol>().Select(on => on.OriginalDefinition))
            {
                Work.Step();

                if (met.Add(on))
                {
                    open.Push(on);
                }
            }
        }

        return new CSharpUntouched(names, worded, below, kin, outside);
    }

    /// <summary>
    /// The names that moved, followed through what each declaration of the sources seen is written with: a member whose
    /// type, whose constraint or whose constant names what moved is another, though its text is the same.
    /// </summary>
    private sealed class Walk
    {
        private readonly Dictionary<string, List<(CSharpSurface In, CSharpSurface.Declared One)>> _byType = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<(CSharpSurface In, CSharpSurface.Declared One)>> _byValue = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<CSharpSurface>> _byUsing = new(StringComparer.Ordinal);
        private readonly HashSet<CSharpSurface.Declared> _met = new(ReferenceEqualityComparer.Instance);
        private HashSet<CSharpSurface.Declared>? _setting;
        private readonly HashSet<string> _came = new(StringComparer.Ordinal);
        private readonly HashSet<(string Name, bool Type, bool Told)> _named = [];
        private readonly Queue<(string Name, bool Type, bool Told)> _open = [];

        // Of what is asked for by a type's name: the names come to so far, the files that write each name, those that write one of the names, what was passed over in each other, and what is to be looked at after all.
        private readonly HashSet<string> _told = new(StringComparer.Ordinal);
        private Dictionary<string, List<CSharpSurface>>? _writers;
        private readonly HashSet<CSharpSurface> _says = [];
        private readonly Dictionary<CSharpSurface, List<CSharpSurface.Declared>> _passed = [];
        private readonly Queue<CSharpSurface.Declared> _again = [];

        private readonly HashSet<string> _managed = new(StringComparer.Ordinal);
        private readonly Queue<string> _openManaged = [];
        private readonly HashSet<string> _made = new(StringComparer.Ordinal);
        private readonly Queue<(string Name, bool Kin)> _openMade = [];
        private readonly HashSet<string> _lookedAt = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Holding>> _holding = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _global = new(StringComparer.Ordinal);
        private readonly Func<string, IReadOnlyList<IReadOnlySet<string>>?> _holders;
        private readonly Func<string, IEnumerable<string>?> _saying;
        private readonly IReadOnlyList<Seen> _seen;
        private readonly Func<string, string, bool> _hidden;

        /// <summary>A structure as one build has it, <paramref name="left"/> of what holds it out of <c>unmanaged</c> not moved yet.</summary>
        private sealed class Holding(string whole, int left)
        {
            public string Whole => whole;

            public int Left { get; set; } = left;
        }

        /// <summary>Reads what <paramref name="seen"/> are written with.</summary>
        /// <param name="seen">The sources.</param>
        /// <param name="holders">What holds the structure of a whole name out of <c>unmanaged</c>, a set each build that has it (<see cref="CSharpReach.Holders"/>).</param>
        /// <param name="saying">The names one of which a file writes that says a member of the type of a whole name by that type, but those it told before; null where it may write none.</param>
        /// <param name="hidden">Whether the members of a name of the type of a whole name are private, each.</param>
        public Walk(IReadOnlyList<Seen> seen, Func<string, IReadOnlyList<IReadOnlySet<string>>?> holders, Func<string, IEnumerable<string>?> saying, Func<string, string, bool> hidden)
        {
            (_seen, _holders, _saying, _hidden) = (seen, holders, saying, hidden);

            foreach (var (_, surface) in seen)
            {
                foreach (var name in surface.UsingNames)
                {
                    Work.Step();
                    Of(_byUsing, name).Add(surface);
                }

                foreach (var (alias, names) in surface.GlobalAliases)
                {
                    foreach (var name in names)
                    {
                        Work.Step();
                        Of(_global, name).Add(alias);
                    }
                }

                foreach (var one in surface.Declarations)
                {
                    foreach (var name in one.Shown.TypeNames)
                    {
                        Index(_byType, surface, name, one);
                    }

                    foreach (var name in one.Shown.ValueNames)
                    {
                        Index(_byValue, surface, name, one);
                    }
                }
            }

            static void Index(Dictionary<string, List<(CSharpSurface In, CSharpSurface.Declared One)>> by, CSharpSurface surface, string name, CSharpSurface.Declared one)
            {
                Work.Step();
                Of(by, name).Add((surface, one));

                // One written by an alias of its file is written with what that stands for.
                foreach (var meant in surface.Aliases.GetValueOrDefault(name) ?? [])
                {
                    Work.Step();
                    Of(by, meant).Add((surface, one));
                }
            }

            static List<T> Of<T>(Dictionary<string, List<T>> by, string name) => by.TryGetValue(name, out var held) ? held : by[name] = [];
        }

        /// <summary>The names a file that writes one of them is asked by.</summary>
        public HashSet<string> Asked { get; } = new(StringComparer.Ordinal);

        /// <summary>The members, and the types declared in another, looked up by the type they are in, each with the whole names of those: a file that writes one is asked unless the compiler proves it untouched (<see cref="CSharpUntouched"/>).</summary>
        public Dictionary<string, HashSet<string>> Looked { get; } = new(StringComparer.Ordinal);

        /// <summary>Those, and each a text alone may name out of the files of its type: a private one, which a test framework finds as it finds any.</summary>
        public Dictionary<string, HashSet<string>> Worded { get; } = new(StringComparer.Ordinal);

        /// <summary>The names of the members that are found wherever they were, though they are of another type: a file is asked for one by what its last binding is of (<see cref="Meets"/>).</summary>
        public HashSet<string> Bound { get; } = new(StringComparer.Ordinal);

        /// <summary>Of <see cref="Bound"/>, those a name written alone, on no value, may be bound to where its type is not at hand: a static one's, by a using directive of its type.</summary>
        public HashSet<string> Bare { get; } = new(StringComparer.Ordinal);

        /// <summary>Each type a member of which moved, by its whole name.</summary>
        public HashSet<string> Touched { get; } = new(StringComparer.Ordinal);

        /// <summary>Each type a member of which moved that a value of it is compared or printed by, by its whole name: what the compiler makes of a type that holds one runs it with no word of either.</summary>
        public HashSet<string> Compared { get; } = new(StringComparer.Ordinal);

        /// <summary>Each type a constructor of which moved, by its whole name: met wherever a value of it is made or handed on, with no word of it.</summary>
        public HashSet<string> Making { get; } = new(StringComparer.Ordinal);

        /// <summary>The questions what moved answers (<see cref="CSharpQuestionsAsked.AnsweredBy"/>).</summary>
        public CSharpQuestions Answered { get; private set; }

        /// <summary>Each type a member of which moved that answers how a value of it is made with no name of it, by its whole name; null for a member met on values of other types, an extension's.</summary>
        public HashSet<string?> Collecting { get; } = [];

        /// <summary>Of those, each a member of which moved that C# takes an extension's for too: where the type is static, it may be one.</summary>
        public HashSet<string> Extending { get; } = new(StringComparer.Ordinal);

        /// <summary>The names a value of a type a constructor of which moved is had by: of what is written with the type, at any remove.</summary>
        public HashSet<string> Given { get; } = new(StringComparer.Ordinal);

        /// <summary>Of those, the names of the types themselves, of those built on them and of what stands for one: what writes one where a type is written.</summary>
        public HashSet<string> Kin { get; } = new(StringComparer.Ordinal);

        /// <summary>A type or a namespace of the simple name <paramref name="name"/> came, went or moved.</summary>
        /// <param name="name">Its simple name.</param>
        /// <param name="within">The whole name of what one that came or went is declared in; null of any other.</param>
        public void Type(string name, string? within = null)
        {
            var told = within is not null && Told(within);

            // An attribute is written with its ending or without it.
            foreach (var one in CSharpSurface.AttributeNames(name))
            {
                if (!told)
                {
                    Asked.Add(one);
                }
                else
                {
                    Look(Looked, one, within!);
                    Look(Worded, one, within!);
                }

                _came.Add(one);
                Follow(one, type: true, told);
            }
        }

        private static void Look(Dictionary<string, HashSet<string>> among, string name, string on) => (among.TryGetValue(name, out var known) ? known : among[name] = new HashSet<string>(StringComparer.Ordinal)).Add(on);

        /// <summary>Whether the file <paramref name="surface"/> writes the name of a type come to by its name, or of one built on it.</summary>
        public bool Says(CSharpSurface surface) => _says.Contains(surface);

        /// <summary>
        /// Whether what is declared in <paramref name="type"/> is asked for by the files alone that write its name or that of one built on it, which are told from now on: what was passed over in a file that is one of them now is looked at
        /// after all, so what is come to late is followed as what moved is.
        /// </summary>
        private bool Told(string type)
        {
            if (_saying(type) is not { } names)
            {
                return false;
            }

            foreach (var name in names)
            {
                Work.Step();

                if (!_told.Add(name))
                {
                    continue;
                }

                foreach (var surface in (_writers ??= Writers()).GetValueOrDefault(name) ?? [])
                {
                    Work.Step();

                    if (_says.Add(surface) && _passed.Remove(surface, out var passed))
                    {
                        passed.ForEach(_again.Enqueue);
                    }
                }
            }

            return true;
        }

        /// <summary>The files that write each name.</summary>
        private Dictionary<string, List<CSharpSurface>> Writers()
        {
            var writers = new Dictionary<string, List<CSharpSurface>>(StringComparer.Ordinal);

            foreach (var (_, surface) in _seen)
            {
                foreach (var name in surface.Written)
                {
                    Work.Step();
                    (writers.TryGetValue(name, out var those) ? those : writers[name] = []).Add(surface);
                }
            }

            return writers;
        }

        private void Follow(string name, bool type, bool told)
        {
            if (_named.Add((name, type, told)))
            {
                _open.Enqueue((name, type, told));
            }
        }

        /// <summary>The member <paramref name="name"/> of <paramref name="within"/> came, went or moved; false where every file is asked for it.</summary>
        /// <param name="within">What it is declared in.</param>
        /// <param name="name">Its name.</param>
        /// <param name="extends">Whether it is met on values of other types, as an extension's is.</param>
        /// <param name="bound">Whether it is found wherever it was: the files bound to it are asked, not each that writes its name.</param>
        /// <param name="bare">Whether one so found may be written alone where its type is not at hand (<see cref="Bare"/>).</param>
        /// <param name="stood">Whether it was no more to be seen before than it is now: it came, or what it is written with alone moved.</param>
        /// <param name="follows">Whether what it is written with alone moved: it is there as it was.</param>
        public bool Member(string within, string name, bool extends, bool bound = false, bool bare = false, bool stood = false, bool follows = false)
        {
            if (name is CSharpSurface.Operator or CSharpSurface.StaticConstructor)
            {
                return false;
            }

            var type = CSharpSurface.Outer(within);
            Touched.Add(type);
            Answers(within, name, follows);

            if (name is WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode or WellKnownMemberNames.ObjectToString)
            {
                Compared.Add(type);
            }

            if (name == CSharpSurface.Constructor)
            {
                Constructed(type);
                Made(SimpleOf(type), kin: true);
                return true;
            }

            // One found wherever it was, of no constant, changes no value written with it: a constant or an attribute's argument may hold its name alone.
            if (bound)
            {
                Bound.Add(name);

                if (bare)
                {
                    Bare.Add(name);
                }

                return true;
            }

            // One looked up by its type alone is met by a constant or an attribute's argument that says the type, and by the places that name it. Code looks a private one up in the files of its type alone, each of which is asked.
            if (!extends && !CSharpSurface.IsExtension(within) && CSharpSurface.IsToldByPlaces(name) && Told(type))
            {
                if (!stood || !_hidden(type, name))
                {
                    Look(Looked, name, type);
                }

                Look(Worded, name, type);

                Follow(name, type: false, told: true);
                return true;
            }

            Asked.Add(name);
            Follow(name, type: false, told: false);
            return true;
        }

        /// <summary>
        /// Counts the questions the member <paramref name="name"/> of <paramref name="within"/> answers, which moved, or went with its type. One that is there as it was, of which what it is written with alone moved
        /// (<paramref name="follows"/>), answers none of what its types do not decide (<see cref="CSharpQuestionsAsked.AnsweredByStanding"/>).
        /// </summary>
        public void Answers(string within, string name, bool follows = false)
        {
            var answers = CSharpQuestionsAsked.AnsweredBy(ExtractSurfaceKinds.Member, name) & ~(follows ? CSharpQuestionsAsked.AnsweredByStanding : CSharpQuestions.None);
            Answered |= answers;

            if (answers.HasFlag(CSharpQuestions.Params))
            {
                var type = CSharpSurface.Outer(within);
                Collecting.Add(name == CSharpSurface.Constructor || !CSharpSurface.IsExtension(within) ? type : null);

                if (CSharpSurface.IsCollectingExtended(name))
                {
                    Extending.Add(type);
                }
            }
        }

        /// <summary>
        /// What a value of the structure <paramref name="whole"/> holds moved, or what one of those types is: where that may make it <c>unmanaged</c>, or no more so, a call
        /// given a value of it may take another method, so whatever writes the name of anything written with it is asked - for a value of it is had by no other name, but by a constructor
        /// that gives one, which each file bound to it is asked for. A structure is looked at once: what holds it is told as each of those moves (<see cref="Came"/>).
        /// </summary>
        public void Holds(string whole)
        {
            if (!_lookedAt.Add(whole))
            {
                return;
            }

            if (_holders(whole) is not { } builds)
            {
                Managed(SimpleOf(whole));
                return;
            }

            foreach (var build in builds)
            {
                var left = Work.Each(build).Where(name => !_managed.Contains(name) && !_came.Contains(name)).ToList();

                if (left.Count == 0)
                {
                    Managed(SimpleOf(whole));
                    return;
                }

                var holding = new Holding(whole, left.Count);

                foreach (var name in left)
                {
                    (_holding.TryGetValue(name, out var those) ? those : _holding[name] = []).Add(holding);
                }
            }
        }

        /// <summary>The type <paramref name="name"/> moved: each structure nothing else holds may be otherwise too.</summary>
        private void Came(string name)
        {
            if (!_holding.Remove(name, out var those))
            {
                return;
            }

            foreach (var holding in those)
            {
                Work.Step();

                if (--holding.Left == 0)
                {
                    Managed(SimpleOf(holding.Whole));
                }
            }
        }

        /// <summary>Each file that makes a value of <paramref name="type"/> is asked: by the type's name, or bound to a constructor of it.</summary>
        private void Constructed(string type)
        {
            Making.Add(type);
            Asked.UnionWith(CSharpSurface.AttributeNames(SimpleOf(type)));
        }

        private void Made(string name, bool kin)
        {
            // One had by a value first, and as a type after, is followed as that too.
            if (_made.Add(name) | (kin && Kin.Add(name)))
            {
                Given.Add(name);
                _openMade.Enqueue((name, kin));
            }
        }

        private void Managed(string name)
        {
            if (_managed.Add(name))
            {
                Asked.Add(name);
                _openManaged.Enqueue(name);
            }
        }

        /// <summary>Follows each name; false where every file is asked.</summary>
        public bool Run()
        {
            while (_open.Count > 0 || _again.Count > 0 || _openManaged.Count > 0 || _openMade.Count > 0)
            {
                while (_openManaged.TryDequeue(out var name))
                {
                    Came(name);

                    // What a whole project writes by another name is written with what that stands for.
                    foreach (var alias in _global.GetValueOrDefault(name) ?? [])
                    {
                        Work.Step();
                        Managed(alias);
                    }

                    foreach (var (_, one) in _byType.GetValueOrDefault(name) ?? [])
                    {
                        Work.Step();
                        Had(one);
                    }
                }

                while (_openMade.TryDequeue(out var made))
                {
                    foreach (var alias in _global.GetValueOrDefault(made.Name) ?? [])
                    {
                        Work.Step();
                        Made(alias, made.Kin);
                    }

                    foreach (var (_, one) in _byType.GetValueOrDefault(made.Name) ?? [])
                    {
                        Work.Step();
                        Asking(one, made.Kin);
                    }
                }

                while (_again.TryDequeue(out var passed))
                {
                    Work.Step();

                    if (!Follows(passed))
                    {
                        return false;
                    }
                }

                // What was looked at just now may have given one of the others more.
                if (!_open.TryDequeue(out var at))
                {
                    continue;
                }

                Work.Step();

                IEnumerable<(CSharpSurface In, CSharpSurface.Declared One)> writing = _byValue.GetValueOrDefault(at.Name) ?? [];

                if (at.Type)
                {
                    Came(at.Name);
                    writing = writing.Concat(_byType.GetValueOrDefault(at.Name) ?? []).Concat((_byUsing.GetValueOrDefault(at.Name) ?? []).SelectMany(surface => surface.Declarations.Select(one => (surface, one))));
                }

                foreach (var (within, one) in writing)
                {
                    Work.Step();

                    // One written where nothing says a type that holds one of the name means another, unless one that is said there is come to yet.
                    if (at.Told && !_says.Contains(within))
                    {
                        (_passed.TryGetValue(within, out var passed) ? passed : _passed[within] = []).Add(one);
                    }
                    else if (!Follows(one))
                    {
                        return false;
                    }
                }
            }

            return true;

            bool Follows(CSharpSurface.Declared one)
            {
                // What a structure holds is looked at each time: whether a type of it moved is known as each name comes.
                if (one.Kind == ExtractSurfaceKinds.Storage)
                {
                    Holds(Whole(one.In, one.Name));
                    return true;
                }

                return !_met.Add(one) || Met(one);
            }

            // Whether it is marked by a name that may say it sets what its type requires: by which type the name is of now, a constructor of no arguments requires none given, or does.
            bool Setting(CSharpSurface.Declared one)
                => (_setting ??= CSharpSurface.AttributeNames("SetsRequiredMembersAttribute").SelectMany(name => _byType.GetValueOrDefault(name) ?? []).Select(setting => setting.One).ToHashSet<CSharpSurface.Declared>(ReferenceEqualityComparer.Instance)).Contains(one);

            bool Met(CSharpSurface.Declared one) => one.Kind switch
            {
                ExtractSurfaceKinds.Member => Member(one.In, one.Name, one.Extends, stood: true, follows: !Setting(one)),
                ExtractSurfaceKinds.Space or ExtractSurfaceKinds.Code or ExtractSurfaceKinds.Makes => true,
                _ => false,
            };

            // What is written with a type a value may be had by: a member by its name; a constructor, an operator or an indexer by its type's; a delegate, or a type built on it, by its own and what is written with that.
            void Asking(CSharpSurface.Declared one, bool kin)
            {
                switch (one.Kind)
                {
                    case ExtractSurfaceKinds.Member when one.Name is CSharpSurface.Operator or CSharpSurface.Indexer or CSharpSurface.Constructor:
                        Made(SimpleOf(CSharpSurface.Outer(one.In)), kin: false);
                        break;

                    case ExtractSurfaceKinds.Member:
                        Given.Add(one.Name);
                        break;

                    case ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Head:
                        Made(CSharpSurface.Simple(one.Name), kin);
                        break;
                }
            }

            // What is written with a structure that is unmanaged no more, or is now: it is found wherever it was, and a value of the structure may be had by it.
            void Had(CSharpSurface.Declared one)
            {
                switch (one.Kind)
                {
                    case ExtractSurfaceKinds.Storage:
                        Holds(Whole(one.In, one.Name));
                        break;

                    // An operator is met by no name: by one of the type it is in, of which one side is.
                    case ExtractSurfaceKinds.Member when one.Name is CSharpSurface.Operator or CSharpSurface.Indexer:
                        Managed(SimpleOf(CSharpSurface.Outer(one.In)));
                        break;

                    // One it gives a value of may be called with no word of its type: each file bound to it is asked.
                    case ExtractSurfaceKinds.Member when one.Name is CSharpSurface.Constructor:
                        Constructed(CSharpSurface.Outer(one.In));
                        break;

                    case ExtractSurfaceKinds.Member when one.Name is not CSharpSurface.StaticConstructor:
                        Asked.Add(one.Name);
                        break;

                    // A delegate gives one, or a type built on it has members of it.
                    case ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Head:
                        Managed(CSharpSurface.Simple(one.Name));
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Each type a member or a type in which moved that has the name of one a type it is built on requires: C# lets a required one be hidden by none, and takes a type in which one is for one that
    /// requires nothing, so whether it has a constructor of no arguments that requires none given is otherwise with that member there or not. The types that moved are read with those they are built on, each once.
    /// </summary>
    private HashSet<string> Hiding(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types)
    {
        var hiding = new HashSet<string>(StringComparer.Ordinal);
        var named = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var (kind, within, name) in _moving.Keys)
        {
            Work.Step();

            if (within.Length > 0 && kind is ExtractSurfaceKinds.Member or ExtractSurfaceKinds.Type && types.ContainsKey(CSharpSurface.Outer(within)))
            {
                (named.TryGetValue(CSharpSurface.Outer(within), out var those) ? those : named[CSharpSurface.Outer(within)] = []).Add(CSharpSurface.Simple(name));
            }
        }

        var built = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
        var met = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var open = new Stack<(INamedTypeSymbol Type, IReadOnlyList<string>? Left)>();

        foreach (var symbol in named.Keys.SelectMany(whole => types[whole]))
        {
            for (var at = symbol; met.Add(at);)
            {
                Work.Step();

                if (at.BaseType?.OriginalDefinition is not { } on)
                {
                    open.Push((at, null));
                    break;
                }

                (built.TryGetValue(on, out var those) ? those : built[on] = []).Add(at);
                at = on;
            }
        }

        // From each type to those built on it, with what those above it require.
        var required = new Dictionary<string, int>(StringComparer.Ordinal);

        while (open.TryPop(out var at))
        {
            Work.Step();

            if (at.Left is { } left)
            {
                foreach (var name in left)
                {
                    required[name]--;
                }

                continue;
            }

            if (!CSharpBinder.Outside(at.Type) && CSharpSurface.WholeOf(at.Type) is var whole && Work.Each(named.GetValueOrDefault(whole) ?? []).Any(name => required.GetValueOrDefault(name) > 0))
            {
                hiding.Add(whole);
            }

            var its = Work.Each(at.Type.GetMembers()).Where(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }).Select(member => member.Name).ToList();

            foreach (var name in its)
            {
                required[name] = required.GetValueOrDefault(name) + 1;
            }

            open.Push((at.Type, its));

            foreach (var on in built.GetValueOrDefault(at.Type) ?? [])
            {
                open.Push((on, null));
            }
        }

        return hiding;
    }

    /// <summary>
    /// Each structure that holds one which may hold itself, at any remove, where it did not as it was last bound, or the other way round. The code is in error there, and the compiler passes over a value of
    /// such a structure as it tells whether one that holds it is <c>unmanaged</c>: so that is otherwise, though each of them holds what is of a class as it did. What holds what is told of the structures as they
    /// stand, and of what moved as the last binding of its file says.
    /// </summary>
    private List<string> Ringed(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types)
    {
        if (!_moving.Keys.Any(key => key.Kind is ExtractSurfaceKinds.Storage or ExtractSurfaceKinds.Type))
        {
            return [];
        }

        var moved = _moving.Keys.Where(key => key.Kind == ExtractSurfaceKinds.Type).Select(key => CSharpSurface.Simple(key.Name)).ToHashSet(StringComparer.Ordinal);
        var holds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var holders = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var otherwise = new HashSet<(string From, string To)>();

        foreach (var (whole, symbols) in types)
        {
            foreach (var field in symbols.Where(symbol => symbol.TypeKind == TypeKind.Struct).SelectMany(symbol => symbol.GetMembers()).OfType<IFieldSymbol>().Where(field => !field.IsStatic))
            {
                Work.Step();
                var name = field.AssociatedSymbol?.Name ?? field.Name;

                foreach (var held in Structures(field.Type))
                {
                    Held(field.ContainingType.Name, held, moved.Contains(held) || moved.Contains(field.ContainingType.Name) || _moving.ContainsKey(KeyOf(ExtractSurfaceKinds.Storage, whole)));
                    (holders.TryGetValue(held, out var those) ? those : holders[held] = new HashSet<string>(StringComparer.Ordinal)).Add(whole);
                }
            }
        }

        foreach (var was in _moved.Select(file => file.Was).OfType<FileExtract>())
        {
            Before(was);
        }

        var rings = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (var ring in Components.Of(holds.Keys, name => holds.GetValueOrDefault(name) ?? [], StringComparer.Ordinal))
        {
            foreach (var name in ring)
            {
                rings[name] = ring;
            }
        }

        return [.. Work.Each(otherwise).Where(way => ReferenceEquals(rings[way.From], rings[way.To])).Select(way => rings[way.From]).Distinct<IReadOnlyList<string>>(ReferenceEqualityComparer.Instance)
            .SelectMany(ring => ring).SelectMany(name => Work.Each(holders.GetValueOrDefault(name) ?? [])).Distinct(StringComparer.Ordinal)];

        void Held(string from, string to, bool way)
        {
            (holds.TryGetValue(from, out var those) ? those : holds[from] = new HashSet<string>(StringComparer.Ordinal)).Add(to);

            if (way)
            {
                otherwise.Add((from, to));
            }
        }

        // What each structure of the file held by a member that moved, and by a parameter its code kept: what the reference there is to.
        void Before(FileExtract was)
        {
            var rows = was.Surface?.Rows ?? [];
            var storing = Work.Each(rows).Where(row => row.Kind == ExtractSurfaceKinds.Storage && _moving.ContainsKey(row.Key)).Select(row => row.Whole).ToHashSet(StringComparer.Ordinal);

            if (storing.Count == 0)
            {
                return;
            }

            var places = new Dictionary<int, string>();

            foreach (var row in rows)
            {
                Work.Step();

                if (row.Kind == ExtractSurfaceKinds.Storage ? storing.Contains(row.Whole) : row.Kind == ExtractSurfaceKinds.Member && row.Name != CSharpSurface.Constructor && storing.Contains(row.In) && _moving.ContainsKey(row.Key))
                {
                    places[row.At] = SimpleOf(row.Kind == ExtractSurfaceKinds.Storage ? row.Whole : row.In);
                }
            }

            var from = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var (id, at) in ExtractBoundTo.PlacesOf(was))
            {
                if (places.TryGetValue(at, out var name))
                {
                    from[id] = name;
                }
            }

            foreach (var reference in was.References)
            {
                Work.Step();

                if (from.TryGetValue(reference.From.Whole(), out var name))
                {
                    foreach (var target in reference.Targets ?? [])
                    {
                        Held(name, SimpleOf(target[(target.LastIndexOfAny(['/', ':']) + 1)..]), way: true);
                    }
                }
            }
        }

        // The simple name of each structure of the sources a value of the type may hold by its type alone: its own, and each it is made with.
        static IEnumerable<string> Structures(ITypeSymbol type)
        {
            var open = new Stack<ITypeSymbol>([type]);

            while (open.TryPop(out var at))
            {
                Work.Step();

                // One gone may have been a structure, and held as one.
                if (at is not INamedTypeSymbol { TypeKind: TypeKind.Struct or TypeKind.Error } named)
                {
                    continue;
                }

                if (named.TypeKind == TypeKind.Error || !CSharpBinder.Outside(named.OriginalDefinition))
                {
                    yield return named.Name;
                }

                for (var within = named; within is not null; within = within.ContainingType)
                {
                    foreach (var with in within.TypeArguments)
                    {
                        open.Push(with);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Whether the property or field <paramref name="name"/> of <paramref name="types"/>, one type as each build has it, is found wherever it was once it is
    /// of another type: C# finds a member by its name and where it is looked for, by what it is of only where it is called - so
    /// not one of a type that may be called, nor one looked up by a name no code writes, whose type decides whether it is taken.
    /// </summary>
    private static bool IsFoundWhereItWas(IReadOnlyList<INamedTypeSymbol>? types, string name)
        => types is not null && !CSharpSurface.IsLookedUp(name) && types.All(type => type.GetMembers(name) is { Length: > 0 } members && members.All(member => (member switch
        {
            IPropertySymbol { IsIndexer: false } property => property.Type,
            IFieldSymbol { IsConst: false } field => field.Type,
            _ => null,
        }) is { TypeKind: not (TypeKind.Delegate or TypeKind.Dynamic or TypeKind.Error or TypeKind.FunctionPointer or TypeKind.TypeParameter) }));

    /// <summary>
    /// What keeps the structure <paramref name="whole"/>, <paramref name="types"/> as each build has it, from being <c>unmanaged</c> where it was not, or the other way round: the
    /// simple name of each class, interface or delegate it holds as it did - an array's none, which never moves -, a set each build where it is a structure. Where one is empty, or once
    /// every type of one moved, it may be otherwise; null where no build has it, so nothing is told.
    /// </summary>
    /// <param name="types">The structure, as each build holds it.</param>
    /// <param name="whole">Its whole name.</param>
    private List<IReadOnlySet<string>>? Holders(IReadOnlyList<INamedTypeSymbol>? types, string whole)
    {
        return types?.Where(type => type.IsValueType)
            .Select(IReadOnlySet<string> (type) => type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic && Holds(field)).Select(field => field.Type.Name).ToHashSet(StringComparer.Ordinal)).ToList();

        bool Holds(IFieldSymbol field)
        {
            Work.Step();
            var name = field.AssociatedSymbol?.Name ?? field.Name;

            // A field only code makes - a parameter's the code keeps, a property's its accessors write - may be there now alone, though what it is of shows as it did.
            var written = field.AssociatedSymbol is IPropertySymbol property
                ? property.DeclaringSyntaxReferences.All(at => at.GetSyntax() switch
                {
                    ParameterSyntax => true,
                    PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } => accessors.Any(accessor => accessor.Body is null && accessor.ExpressionBody is null),
                    _ => false,
                })
                : !field.IsImplicitlyDeclared;

            return written && !_moving.ContainsKey((ExtractSurfaceKinds.Member, whole, name[(name.LastIndexOf('.') + 1)..]))
                && field.Type is IArrayTypeSymbol or { TypeKind: TypeKind.Class or TypeKind.Interface or TypeKind.Delegate };
        }
    }

    /// <summary>Whether <paramref name="kind"/> holds of a type a member of which moved that answers how a value of it is made, or of one built on it (<see cref="Walk.Collecting"/>): so wherever that is not told of each.</summary>
    private static bool MayBe(IReadOnlyDictionary<string, List<INamedTypeSymbol>> types, Walk walk, Func<INamedTypeSymbol, bool> kind)
    {
        // A static class may hold what is looked up on any other type, an extension's, and one gone may have been one.
        if (walk.Collecting.Any(type => type is null || !types.ContainsKey(type)) || walk.Extending.Any(type => !types.TryGetValue(type, out var those) || those.Any(each => each.IsStatic)))
        {
            return true;
        }

        // Each type is looked at once, whatever many are built on it: whether one of its bases is one of those is told as its base is.
        var built = new Dictionary<INamedTypeSymbol, bool>(SymbolEqualityComparer.Default);
        return types.Values.SelectMany(symbols => symbols).Any(symbol => IsBuiltOnOne(symbol) && kind(symbol));

        bool IsBuiltOnOne(INamedTypeSymbol symbol)
        {
            var above = new Stack<INamedTypeSymbol>();
            var found = false;

            for (var at = symbol; at is not null && !built.TryGetValue(at, out found); at = CSharpBinder.Outside(at) ? null : at.BaseType?.OriginalDefinition)
            {
                Work.Step();
                above.Push(at);
            }

            while (above.TryPop(out var at))
            {
                built[at] = found |= walk.Collecting.Contains(CSharpSurface.WholeOf(at));
            }

            return found;
        }
    }

    /// <summary>Each type the sources of <paramref name="compiled"/> declare, by its whole name, as each build's compiler holds it.</summary>
    private static Dictionary<string, List<INamedTypeSymbol>> TypesOf(IReadOnlyList<CSharpCompiled> compiled)
    {
        var types = new Dictionary<string, List<INamedTypeSymbol>>(StringComparer.Ordinal);
        var open = new Stack<INamespaceOrTypeSymbol>(compiled.Select(build => build.Compilation?.Assembly.GlobalNamespace).OfType<INamespaceOrTypeSymbol>());

        while (open.TryPop(out var at))
        {
            Work.Step();

            if (at is INamedTypeSymbol type)
            {
                var whole = CSharpSurface.WholeOf(type);
                (types.TryGetValue(whole, out var held) ? held : types[whole] = []).Add(type);
            }

            foreach (var inner in at is INamespaceSymbol space ? space.GetMembers() : (IEnumerable<INamespaceOrTypeSymbol>)at.GetTypeMembers())
            {
                open.Push(inner);
            }
        }

        return types;
    }

    /// <summary>Each class, structure, record and enum <paramref name="tree"/> declares, in its order: none in the code of a member.</summary>
    internal static IEnumerable<BaseTypeDeclarationSyntax> TypesOf(SyntaxTree tree)
        => tree.GetRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .OfType<BaseTypeDeclarationSyntax>().Where(type => type is not ExtensionBlockDeclarationSyntax);

    /// <summary>The ids of the nodes of <paramref name="extract"/> declared where <paramref name="rows"/> begin.</summary>
    private static IEnumerable<string> IdsAt(FileExtract? extract, IReadOnlyCollection<ExtractSurfaceRow> rows)
    {
        if (extract is null || rows.Count == 0)
        {
            return [];
        }

        var at = rows.Select(row => row.At).ToHashSet();
        return ExtractBoundTo.PlacesOf(extract).Where(place => at.Contains(place.At)).Select(place => place.Id);
    }

    /// <summary>The ids of each of <paramref name="types"/> and of its constructors, as <paramref name="extract"/>, one of its files', holds them.</summary>
    private static IEnumerable<string> IdsOf(FileExtract? extract, HashSet<string> types)
        => IdsAt(extract, [.. Work.Each(extract?.Surface?.Rows ?? []).Where(row => (row.Kind == ExtractSurfaceKinds.Type && types.Contains(row.Whole)) || (row is { Kind: ExtractSurfaceKinds.Member, Name: CSharpSurface.Constructor } && types.Contains(row.In)))]);

    private static string SimpleOf(string whole) => CSharpSurface.Simple(whole[(whole.LastIndexOf('.') + 1)..]);

    private static string Whole(string within, string name) => within.Length == 0 ? name : $"{within}.{name}";

    private static (string Kind, string In, string Name) KeyOf(string kind, string whole)
        => whole.LastIndexOf('.') is >= 0 and var at ? (kind, whole[..at], whole[(at + 1)..]) : (kind, string.Empty, whole);
}
