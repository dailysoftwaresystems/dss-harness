using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Binds the C# files of a repository by its projects' compilers (<see cref="CSharpCompilations"/>): each file is read as its
/// project's compiler parsed it (<see cref="CSharpExtractor.Read(CodeFileInput, CompilationUnitSyntax, CSharpReadSites)"/>),
/// and each reference it makes is given what the compiler bound it to (<see cref="ExtractReference.Targets"/>) - a declaration
/// of the repository by its node, every part of a partial one; one of no file of the repository's by its outside id
/// (<see cref="CodeGraphOutside"/>) - by the symbol, never a name. What the code runs that no name of it writes - an
/// operator, a conversion, a <c>foreach</c>'s enumerator, a <c>using</c>'s <c>Dispose</c>, an <c>await</c>'s awaiter, a
/// collection's <c>Add</c> - an initializer's or a collection expression's -, a list pattern's length, indexer and slice, the
/// <c>true</c> or <c>false</c> a conditional operator asks, a base constructor no initializer names, an attribute's constructor - is read from each body's
/// operations (<see cref="IOperation"/>) and given as a reference of its own, where it reaches a declaration of the
/// repository no reference of the same node already reaches. Each interface member a type's member answers, what runs a
/// member no reference names - a type's initializers - and what a test another file declares finds on a type of the file
/// are edges (<see cref="ExtractEdge"/>, of each of its kinds); a handler an event's <c>+=</c> stores is reached from the
/// member that writes it, never from a raise of the event. A reference the compiler cannot bind is a doubt with the compiler's own error, a
/// <c>dynamic</c> one a doubt as it is. Nothing of the repository runs: binding is the compiler's reading.
/// </summary>
public static partial class CSharpBinder
{
    /// <summary>
    /// The extract of a C# file no compilation binds - one no project's build compiles, or of a project its build tool gives no
    /// command line of or whose restore failed: read from its syntax, no reference of it linked (each bound to nothing), and
    /// the file marked at its first line with <paramref name="why"/>.
    /// </summary>
    /// <param name="input">The file.</param>
    /// <param name="why">Why no compilation binds it, in the build tool's or the restore's own words where they said it.</param>
    /// <param name="lack">What its whole project lacked to be bound (<see cref="FileExtract.Lack"/>); null where it is not of a project none of whose builds compiles.</param>
    public static FileExtract UnboundOf(CodeFileInput input, string why, ExtractLack? lack = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrEmpty(why);

        var read = CSharpRazor.Is(input.Path) ? RazorExtractor.Read(input, null).Whole : CSharpApps.Projected(CSharpExtractor.Read(CSharpExtractor.Name, input), input.Path, input.Text);
        return (lack is null ? read.UnboundBy(why) : read.UnboundBy(lack)).WithDigests(input.Text);
    }

    /// <summary>
    /// The bound extract of each file of the repository the compilations of <paramref name="compiled"/> compile - of the projects
    /// of <paramref name="only"/>, where it names some - by its path from <paramref name="root"/> with forward separators: one
    /// read of each build that compiles it, the references of every other build's read joined to the first's, so a file of a
    /// project of several target frameworks is bound as each compiles it. A declaration of a file not read again is found by
    /// where its node's declaration begins in the bound extract <paramref name="known"/> holds of the file (<see cref="ExtractNode.At"/>).
    /// A build of a project that does not compile while another does, or one compiled without what its generators write, leaves
    /// what it alone would compile or be given bound by none: each file of it a build binds is marked so, once such a build,
    /// with why (<see cref="CodeGraphResolverMarks.PartlyBound"/>); a build making items of a type whose name its build tool
    /// does not tell (<see cref="CSharpCompiled.Untold"/>) leaves the files they name watched by none, and marks each file of
    /// its project alike, naming each such name and why; one that compiles what no sync makes (<see cref="CSharpCompiled.Unmade"/>) alike, naming it and why; a build whose listing is never kept (<see cref="CSharpCompiled.Unkept"/>)
    /// marks each file of its project alike, said by its kind (<see cref="Unwatched"/>) - one that depends on what is at a path
    /// the tool cannot watch - what decides what its evaluation imports, what a list's function looks at - naming the path and
    /// why, one that depends on what a call answers that no state the tool keeps tells naming the call, and one read with what
    /// a run of its build tool did not tell this sync naming the run and what it said; one read without what its build tool refuses in the project's
    /// response files, where a build of it stops (<see cref="CSharpCompiled.Refused"/>), alike, naming what and where; and a
    /// reference in error of a build compiled without a project of the repository it references names that project and why
    /// (<see cref="CSharpCompiled.Unreferenced"/>). A project another SDK's compiler compiles (<see cref="CSharpCompiled.Elsewhere"/>)
    /// is bound by that compiler's share of the bind, never here; a reference of a build here to one
    /// (<see cref="CSharpCompiled.Across"/>) is bound to the nodes its sources declare, by where that share says they begin,
    /// and what its code does with a value it is given is followed by neither, so each file of the build is marked so.
    /// <para>
    /// With them, what each of those projects' own code reaches (<see cref="ExtractBuilt"/>): every source its builds compile
    /// that is no file of the repository's, read and bound as those files are once each of them is, one at a time
    /// (<see cref="Binding.AddOwn"/>). A project's answer is of its own builds alone, whichever others are bound with it; one
    /// none of whose builds is compiled reaches nothing and is marked, as one that compiles no written file is, with each of
    /// its builds' why.
    /// </para>
    /// </summary>
    /// <param name="compiled">Each build's compilation, those another references before it.</param>
    /// <param name="root">The tree's root, which <paramref name="repository"/>'s paths are from.</param>
    /// <param name="repository">
    /// The files of the repository whose declarations the graph links, by their paths from <paramref name="root"/>: what its
    /// listing holds and reads (<see cref="CodeGraphTree.Linked(string)"/>), as the listing spells them, under the comparer the bind
    /// compares paths by (<see cref="FileSystem.PathCase"/>). Any other source a build compiles - what a build or a generator wrote,
    /// below the root or not - declares no node: what it declares is reached through, and what it reaches itself is its project's.
    /// </param>
    /// <param name="assemblies">The repository's assemblies: the unit each of its builds names its declarations under, compiled or not, and which project writes each file.</param>
    /// <param name="only">The projects whose files are bound, by their files' full paths; every project where null.</param>
    /// <param name="known">The files of the repository not bound again, each with its bound extract, read where a reference bound names a declaration of the file or it may define a test framework's collection; none where null.</param>
    /// <param name="shared">The ids of the bind's declarations, which each compiler's share of it adds its own to; one of its own where null.</param>
    /// <param name="files">
    /// Of the projects bound, the files bound, by their paths from the root; every one where null. Each other is found by
    /// the extract <paramref name="known"/> gives of it - but one that defines a test framework's collection is read all the
    /// same, for a use is bound to each fixture its compilation defines -, and what each project's own code reaches is
    /// read whole.
    /// </param>
    /// <param name="cancellationToken">Stops the bind before its next file.</param>
    /// <param name="together">How many files are read or bound at once: as many as a sync reads where null (<see cref="CodebaseGraphService.ReadTogether"/>). What the bind gives is the same whatever it is.</param>
    /// <param name="read">Called once every file is read and its declarations added, before any reference is bound: what has the other compilers' shares add theirs; nothing where null.</param>
    /// <param name="taken">Given each file as it is bound, by several threads at once: true where it takes the extract, which the bind then holds no more and answers not. Null where the bind answers every one.</param>
    /// <param name="made">Given each semantic model the binder makes, those a file is read and bound by among them, and each text one is bound of, with the file's tree, as each is made, by several threads at once: what a test holds the bind to letting go of. Nothing where null.</param>
    internal static CompilerBound Bind(IReadOnlyList<CSharpCompiled> compiled, string root, HashSet<string> repository, CSharpAssemblies assemblies, IReadOnlySet<string>? only = null, CompilerKnown? known = null, CompilerIds? shared = null, Action? read = null, IReadOnlySet<string>? files = null, CancellationToken cancellationToken = default, int? together = null, Func<string, FileExtract, bool>? taken = null, Action<SyntaxTree, object>? made = null)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(assemblies);

        // Each declaration's id by where it begins, of the unit its id is of (CSharpIds): a file two units compile declares in
        // each, at one place.
        var declared = shared ?? new CompilerIds(CSharpIds.AssemblyOf);
        known ??= CompilerKnown.None;
        var units = CSharpBoundUnits.Of(compiled, assemblies.Units);
        var written = new List<Heading>();
        var once = new Dictionary<Compilation, CompilationReads>();
        var inheriting = new CSharpInheritedAttributes(CSharpLibraries.CollectionAttributes);
        var fixturing = new CSharpInheritedAttributes(CSharpLibraries.FixtureAttributes);
        var bases = new CSharpBases([.. compiled.Select(build => build.Compilation?.Assembly).OfType<IAssemblySymbol>()]);
        var attributes = new CSharpAttributeClasses();
        var models = new TreeModels(compiled, made);
        var arguments = new CSharpFixtureArguments(models.Of, bases);
        var sourced = new CSharpSourced(compiled, root, repository, assemblies.Paths);
        var razors = new ConcurrentDictionary<(string Path, string Unit), Lazy<CSharpRazorFile>>();
        var parameters = new CSharpRazorParameters();

        foreach (var path in known.Paths)
        {
            Work.Step();
            declared.Hold(path, known.Extract);
        }

        // What a build of a project leaves unbound marks each file of the project another build binds: a build not compiled,
        // and one making items of a type whose name its build tool does not tell, whose files nothing watches.
        var unbuilt = new Dictionary<string, List<ExtractDynamic>>(StringComparer.Ordinal);

        foreach (var build in compiled)
        {
            Work.Step();

            if (!build.Compiles)
            {
                Mark(build.Project, $"its build for {build.TargetFramework} is not compiled: {build.Why}");
            }

            if (build.Untold.Count > 0)
            {
                Mark(build.Project, $"its build for {build.TargetFramework} makes items of a type its build tool tells no name of - {string.Join("; ", build.Untold)} - so no file they name is watched");
            }

            if (build.Unmade.Count > 0)
            {
                Mark(build.Project, $"its build for {build.TargetFramework} compiles what a sync does not make - {string.Join("; ", build.Unmade)} - so what names it is bound to nothing");
            }

            if (build.Unkept is { } unkept)
            {
                Mark(build.Project, Unwatched(build.TargetFramework, unkept));
            }

            if (build.Refused is { } refused)
            {
                Mark(build.Project, $"its build for {build.TargetFramework} is read without what its build tool refuses - {refused} - which stops a build of it before it begins");
            }
        }

        // What each project's own code reaches, and each source of it that is read for that: no file of the repository's.
        var owns = new Dictionary<string, OwnCode>(assemblies.Paths);
        var unwritten = new List<(OwnCode Own, Compilation Compilation, SyntaxTree Tree, string? Without)>();
        var mayDefine = new Dictionary<Compilation, bool>();

        foreach (var build in compiled)
        {
            if (build.Compilation is not { } compilation || (only is not null && !only.Contains(build.Project)))
            {
                continue;
            }

            // Each left out with why as every tree says it (CSharpUnreferenced.Of), in the words a project's generators ran
            // without it in: a view may serve the base's extract.
            var without = build.Unreferenced.Count == 0
                ? null
                : $" - its build is compiled without {string.Join("; ", build.Unreferenced.Select(other => CSharpLeftOut.OfProject(PathOf(root, other.Project, assemblies.Paths) ?? other.Project, other.Why)))}";

            var partly = unbuilt.GetValueOrDefault(build.Project) ?? [];
            once.TryAdd(compilation, new CompilationReads());

            // A build compiled without what its generators write - their run failed, stopped before them or ran without a
            // reference - says so on each of its files, naming why: the cause, beside the symptom at each use of what they
            // would have written; met by a change of each project they ran without, however it is referenced.
            if (build.Why is { } failed)
            {
                partly = [.. partly, new ExtractDynamic(1, $"its build for {build.TargetFramework} is compiled without what its generators write: {failed}", CodeGraphResolverMarks.PartlyBound)];
            }

            if (build.Across.Count > 0)
            {
                partly = [.. partly, new ExtractDynamic(1, AcrossWhy(build, root, assemblies.Paths), CodeGraphResolverMarks.PartlyBound)];
            }

            var own = Owning(build.Project);
            own.Whole(partly);

            foreach (var tree in compilation.SyntaxTrees)
            {
                Work.Step();

                if (sourced.PathOf(tree) is not { } path)
                {
                    unwritten.Add((own, compilation, tree, without));
                    continue;
                }

                own.Written = true;

                if (files?.Contains(path) == false && !Defines(compilation, tree, path))
                {
                    continue;
                }

                written.Add(new Heading(path, build, compilation, tree, partly, without, own) { Razor = sourced.RazorAt(tree) });
            }
        }

        // Each file's heads alone: what the code of any file may name of it, and the collections it defines. Its own code is
        // read as it is bound, so the compiler binds each body once. The files are read side by side, and what each tells is
        // held in their order: of two builds of one file, the first's declaration is the one a place is known by.
        var defined = new List<(Compilation Compilation, CollectionKey Key, QualifiedName Fixture)>();
        var headed = SideBySide.Each(
            written,
            file =>
            {
                var heads = Sites(file.Compilation, file.Tree);
                CSharpExtractor.Heads(new CodeFileInput(file.Path, CodeText.Of(file.Tree.GetText().ToString())), file.Tree.GetCompilationUnitRoot(), heads);
                return (Declared: DeclaredIn(file, heads).ToList(), heads.Collections);
            },
            cancellationToken,
            together);

        foreach (var (file, heads) in written.Zip(headed))
        {
            Declare(file.Path, heads.Declared);
            defined.AddRange(heads.Collections.Select(one => (file.Compilation, one.Key, one.Fixture)));
        }

        // A project none of whose builds is compiled - by this compiler, which is the one it is given to - reaches nothing of its
        // own code and says why on itself, each build's own why, as one whose builds compile no written file says what they
        // leave bound in part: said of something always, so no project is left unbound in silence. Each build of each project
        // it is given is said as compiled or not, with why (CompilerBound.Builds): what this compiler alone knows.
        var builds = new Dictionary<string, List<CompilerBuild>>(assemblies.Paths);

        foreach (var build in compiled)
        {
            Work.Step();

            if (build.Elsewhere is not null || (only is not null && !only.Contains(build.Project)))
            {
                continue;
            }

            (builds.TryGetValue(build.Project, out var its) ? its : builds[build.Project] = []).Add(new CompilerBuild(build.TargetFramework, build.Why, build.Compiles));

            if (!build.Compiles && !owns.ContainsKey(build.Project))
            {
                Owning(build.Project).Whole(unbuilt.GetValueOrDefault(build.Project) ?? []);
            }
        }

        read?.Invoke();

        var across = AcrossOf(compiled);
        var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        var collections = new Dictionary<(Compilation Compilation, CollectionKey Key), List<string>>();

        // The fixtures each compilation defines a test framework's collection by, by the key each says it by - the name the
        // compiler reads, the type whose definition makes it: what a use of that compilation's is bound to, as the framework
        // joins them within one assembly.
        foreach (var (compilation, said, fixture) in defined)
        {
            Work.Step();

            if (!collections.TryGetValue((compilation, said), out var fixtures))
            {
                collections[(compilation, said)] = fixtures = [];
            }

            fixtures.Add(fixture.Whole());
        }

        // Where a test framework finds a data source's member: the classes a compilation declares, a class that runs a test a class it
        // is built on declares among them, gone through once and only where a file bound asks it of that compilation.
        var sources = new CSharpDataSources(ClassesOf, tree => sourced.PathOf(tree) is not null, bases);

        // Each file read and bound by one model, let go as its binding ends, as its text is: what the compiler bound of a file,
        // and the lines of it, are held while that file is bound alone (CSharpReadSites.LetGo). The files are bound side by
        // side, and each the builds of one after another: the readings of one file are joined in the
        // builds' order, and a place in its code is known by the first build that declares there.
        foreach (var (path, extract) in SideBySide.Each(
            [.. written.Where(file => files?.Contains(file.Path) != false).GroupBy(file => file.Path, StringComparer.Ordinal)],
            builds => (Path: builds.Key, Extract: BoundIn(builds).Extract is var extract && taken?.Invoke(builds.Key, extract) == true ? null : extract),
            cancellationToken,
            together))
        {
            Work.Step();

            if (extract is not null)
            {
                bound[path] = extract;
            }
        }

        // Each source that is no file of the repository's, once every written file is bound: what each says is kept as what its
        // project reaches alone, in their order.
        foreach (var (own, said) in unwritten.Select(source => source.Own).Zip(SideBySide.Each(unwritten, OwnOf, cancellationToken, together)))
        {
            Work.Step();
            own.Add(said);
        }

        return new CompilerBound(
            bound,
            owns.ToDictionary(project => project.Key, project => project.Value.Built(), assemblies.Paths),
            builds.ToDictionary(project => project.Key, project => (IReadOnlyList<CompilerBuild>)project.Value, assemblies.Paths));

        // The types a compilation of the bind declares in files of the repository's, each part of one, in the order of its files.
        IEnumerable<INamedTypeSymbol> ClassesOf(Compilation compilation)
        {
            foreach (var tree in once.ContainsKey(compilation) ? compilation.SyntaxTrees : [])
            {
                Work.Step();

                if (sourced.PathOf(tree) is null)
                {
                    continue;
                }

                SemanticModel? model = null;

                foreach (var syntax in CSharpReach.TypesOf(tree))
                {
                    Work.Step();

                    if ((model ??= ModelOf(compilation, tree, made)).GetDeclaredSymbol(syntax) is INamedTypeSymbol type)
                    {
                        yield return type;
                    }
                }
            }
        }

        // One file as each of its builds binds it, joined in the builds' order.
        Made BoundIn(IEnumerable<Heading> builds)
        {
            Made? joined = null;

            foreach (var file in builds)
            {
                Work.Step();
                var text = TextOf(file.Tree);
                var its = BoundOf(file, text);
                its = joined is null ? its : Joined(joined, its);
                joined = its with { Extract = its.Extract.WithDigests(file.Razor?.Source.Text ?? text) };
            }

            return joined!;
        }

        Made BoundOf(Heading file, CodeText text)
        {
            var sites = Sites(file.Compilation, file.Tree);
            var each = new Read(file.Path, Extracted(file.Path, file.Build, file.Tree, file.Partly, text, sites), sites, file.Without, null);
            Declare(file.Path, DeclaredIn(file, sites));
            var binding = new Binding(each, text, root, sourced, assemblies, declared, collections, sources, once[file.Compilation], across);
            var bound = new Made(binding.Bound(file.Razor?.Set ?? [], parameters), binding.Sites());

            if (file.Razor is { } razor)
            {
                var (extract, at) = RazorOf(file, sites).Placed(razor, bound.Extract, [.. bound.Sites.Select(site => site?.Start)], RazorOf(file, sites).Folded(sites.Declarations), ImportsOf(file));
                bound = new Made(extract, [.. at.Select(place => place is { } there ? new MadeAt(there, 0, 0) : (MadeAt?)null)]);
            }

            sites.LetGo();
            return bound;
        }

        // What the file's reading declares, each by where the file writes it: of a Razor file, what its generator wrote is
        // the file's own by the file's node it is, and the class it is compiled to begins it.
        IEnumerable<(int At, string Id)> DeclaredIn(Heading file, CSharpReadSites sites)
        {
            if (file.Razor is not { } razor)
            {
                return sites.Declarations.Select(one => (one.Key.SpanStart, one.Value.Whole()));
            }

            var its = RazorOf(file, sites);
            var folded = its.Folded(sites.Declarations);
            return sites.Declarations.Select(one => (razor.KeyOf(one.Key.SpanStart), folded[one.Value].Whole())).Prepend((0, its.Class.Whole()));
        }

        // The Razor file as its build's unit compiles it, read once however many trees its generator wrote of it.
        CSharpRazorFile RazorOf(Heading file, CSharpReadSites sites)
        {
            var unit = units.Of(file.Compilation.Assembly);
            return razors.GetOrAdd((file.Path, unit), at => new Lazy<CSharpRazorFile>(() => new CSharpRazorFile(at.Path, file.Razor!.Source, at.Unit, CSharpRazorFile.TypeOf(file.Tree, sites.Model) ?? CodeGraphIds.FileName(at.Path)))).Value;
        }

        // The class of each file whose directives reach the Razor file, from its project's folder down to its own, by its name.
        IReadOnlyList<(string Name, string Id)> ImportsOf(Heading file)
        {
            var name = CSharpRazor.ImportsOf(file.Path);
            var above = CodeGraphIds.DirectoryOf(PathOf(root, file.Build.Project, assemblies.Paths) ?? string.Empty);
            var imports = new List<(string Name, string Id)>();

            for (var folder = CodeGraphIds.DirectoryOf(file.Path); ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                Work.Step();
                var path = folder.Length == 0 ? name : $"{folder}/{name}";

                if (!string.Equals(path, file.Path, StringComparison.Ordinal) && declared.Of(CSharpIds.AssemblyOf(CSharpIds.Assembly(units.Of(file.Compilation.Assembly)).Keyed(QualifiedName.Of(name), space: false).Whole()), path, 0) is { } id)
                {
                    imports.Add((name[..name.IndexOf('.', StringComparison.Ordinal)], id));
                }

                if (folder.Length <= above.Length)
                {
                    return imports;
                }
            }
        }

        // What the own code of a project says by one source of it that is no file of the repository's.
        OwnCode OwnOf((OwnCode Own, Compilation Compilation, SyntaxTree Tree, string? Without) source)
        {
            Work.Step();
            var name = NameOf(root, source.Tree.FilePath, assemblies.Paths);
            var text = TextOf(source.Tree);
            var sites = Sites(source.Compilation, source.Tree);
            var said = new OwnCode();
            var each = new Read(name, CSharpExtractor.Read(new CodeFileInput(name, text), source.Tree.GetCompilationUnitRoot(), sites), sites, source.Without, said);
            new Binding(each, text, root, sourced, assemblies, declared, collections, sources, once[source.Compilation], across, owning: true).AddOwn();
            sites.LetGo();
            return said;
        }

        CSharpReadSites Sites(Compilation compilation, SyntaxTree tree) => new(ModelOf(compilation, tree, made), inheriting, fixturing, bases, arguments, units);

        // The text of a file as it is bound, made of its tree's nodes and let go with its binding.
        CodeText TextOf(SyntaxTree tree)
        {
            var text = CodeText.Of(tree.GetText().ToString());
            made?.Invoke(tree, text);
            return text;
        }

        // Holds the id of each declaration a reading of the file at that path told, by where it begins.
        void Declare(string path, IEnumerable<(int At, string Id)> told)
        {
            foreach (var (at, id) in told)
            {
                Work.Step();
                declared.Add(CSharpIds.AssemblyOf(id), path, at, id);
            }
        }

        // The extract of a file of the repository's as its build's compiler reads it, unbound yet.
        FileExtract Extracted(string path, CSharpCompiled build, SyntaxTree tree, IReadOnlyList<ExtractDynamic> partly, CodeText text, CSharpReadSites sites)
        {
            var extract = CSharpExtractor.Read(new CodeFileInput(path, text), tree.GetCompilationUnitRoot(), sites);

            // What the build defines of what the file's conditions name: what of the file it compiles.
            if (CSharpExtractor.Conditions(tree.GetCompilationUnitRoot()) is { Count: > 0 } conditions)
            {
                var defines = tree.Options.PreprocessorSymbolNames.ToHashSet(StringComparer.Ordinal);
                extract = extract with { Builds = [new ExtractBuild($"{PathOf(root, build.Project, assemblies.Paths) ?? Path.GetFileName(build.Project)} {build.TargetFramework}", [.. conditions.Where(defines.Contains).Order(StringComparer.Ordinal)])] };
            }

            extract = partly.Count == 0 ? extract : extract with { Dynamic = [.. extract.Dynamic, .. partly] };
            var at = new Dictionary<QualifiedName, int>();

            foreach (var (syntax, id) in sites.Declarations)
            {
                Work.Step();
                at[id] = at.TryGetValue(id, out var before) ? Math.Min(before, syntax.SpanStart) : syntax.SpanStart;
            }

            List<ExtractPlace> also = [.. sites.Declarations.Where(one => at[one.Value] != one.Key.SpanStart).Select(one => new ExtractPlace(one.Value.Whole(), one.Key.SpanStart)).Distinct().OrderBy(place => place.Id, StringComparer.Ordinal).ThenBy(place => place.At)];
            return extract with
            {
                Nodes = [.. extract.Nodes.Select(node => at.TryGetValue(node.Id, out var start) ? node with { At = start } : node)],
                Surface = new ExtractSurface([BuildOf(build, root, assemblies.Paths)], new CSharpSurface(tree.GetCompilationUnitRoot(), new CSharpMeaning(sites.Model, attributes), sourced.KeysOf(tree)).Rows) { Also = also.Count == 0 ? null : also },
            };
        }

        // Whether the file at that path, not bound again, defines a test framework's collection, as its extract says: asked of the
        // extracts of the files alone that declare a type with an attribute, in a compilation that knows the attribute's class.
        bool Defines(Compilation compilation, SyntaxTree tree, string path)
        {
            if (!mayDefine.TryGetValue(compilation, out var may))
            {
                mayDefine[compilation] = may = !compilation.GetTypesByMetadataName(CSharpLibraries.CollectionDefinition).IsEmpty;
            }

            return may && known.Paths.Contains(path) && CSharpReach.TypesOf(tree).Any(type => type.AttributeLists.Count > 0)
                && known.Extract(path)?.Nodes.Any(node => node.SubKind == CodeSubKinds.Fixture) == true;
        }

        // A mark of the whole file each file of the project a build binds bears, with why.
        void Mark(string project, string why) => (unbuilt.TryGetValue(project, out var marks) ? marks : unbuilt[project] = []).Add(new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound));

        // What the own code of the project at that full path reaches, begun once whatever number of builds it has.
        OwnCode Owning(string project)
        {
            if (!owns.TryGetValue(project, out var own))
            {
                owns[project] = own = new OwnCode();
            }

            return own;
        }
    }

    /// <summary>How a file's surface names <paramref name="build"/>, one that compiles it (<see cref="ExtractSurface.Builds"/>).</summary>
    private static string BuildOf(CSharpCompiled build, string root, StringComparer paths)
        => ExtractSurface.Build(PathOf(root, build.Project, paths) ?? Path.GetFileName(build.Project), build.TargetFramework);

    /// <summary>
    /// How a doubt names <paramref name="file"/>, a source that is no file of the repository's: by its path from the root, and
    /// by its name alone where it is below no root or below a folder whose name begins with a dot - where the tool keeps
    /// what a generator wrote -, so no doubt names a place of the machine or of one tree's own.
    /// </summary>
    private static string NameOf(string root, string file, StringComparer paths)
        => PathOf(root, file, paths) is { } below && !below.StartsWith('.') && !below.Contains("/.", StringComparison.Ordinal) ? below : Path.GetFileName(file);

    /// <summary>Why each file of <paramref name="build"/>, which references projects another SDK's compiler compiles, is bound in part: naming each, by its path from the root.</summary>
    private static string AcrossWhy(CSharpCompiled build, string root, StringComparer paths)
        => $"its build for {build.TargetFramework} references {ReportText.Listed(build.Across.Select(other => $"'{PathOf(root, other.Project, paths) ?? other.Project}'").Distinct(StringComparer.Ordinal), "and")}, which another SDK's compiler binds: what it names of it is bound, and what its code does with a value it is given is not followed";

    /// <summary>The project each assembly of the compilations of <paramref name="compiled"/> is of that another compiler compiles (<see cref="CSharpCompiled.Across"/>), by its symbol: a step each reference to one.</summary>
    private static Dictionary<IAssemblySymbol, CSharpAcross> AcrossOf(IReadOnlyList<CSharpCompiled> compiled)
    {
        var across = new Dictionary<IAssemblySymbol, CSharpAcross>(ReferenceEqualityComparer.Instance);

        foreach (var build in compiled)
        {
            foreach (var other in build.Across)
            {
                Work.Step();

                if (build.Compilation!.GetAssemblyOrModuleSymbol(other.Reference) is IAssemblySymbol assembly)
                {
                    across.TryAdd(assembly, other);
                }
            }
        }

        return across;
    }

    /// <summary>
    /// Where the sources of <paramref name="symbol"/>'s compilation declare it, each part of a partial one, by its tree and
    /// where it begins; of a member the compiler makes, where what makes it is declared - a positional record's Deconstruct
    /// by its parameter list, any other by its type. None where no source declares it.
    /// </summary>
    /// <param name="symbol">A declaration, as its compilation declares it.</param>
    internal static IEnumerable<(SyntaxTree Tree, int At)> SpotsOf(ISymbol symbol)
    {
        if (symbol is { IsImplicitlyDeclared: true, ContainingType: { } holder } and not ITypeSymbol)
        {
            return DeconstructedBy(symbol).ToList() is [_, ..] lists ? lists : SpotsOf(holder);
        }

        return PartsOf(symbol).SelectMany(part => part.DeclaringSyntaxReferences).Select(reference => (reference.SyntaxTree, reference.Span.Start));
    }

    /// <summary>Where the bounds of a file's buffers stand (<c>fixed byte data[Size]</c>), in their order, looked for once a file.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SyntaxTree, List<TextSpan>> Lengths = [];

    /// <summary>
    /// What <paramref name="model"/> says the name at <paramref name="site"/> is of. One a call calls is asked of the call, whose
    /// answer is taken where it is a method of that very name: the one the compiler chose, where asked of the name alone it makes
    /// every extension the name may be of before it answers with that one. Any other answer is not of the name, which is asked
    /// itself - a delegate's value called, whose call is its type's Invoke; a call that fails; and, of a compiler before 5.3, one
    /// that fails where a conversion a type declares is made of it, which that compiler answers with the conversion.
    /// </summary>
    /// <param name="model">The compiler's reading of the file.</param>
    /// <param name="site">The syntax a reference is made at.</param>
    internal static SymbolInfo Named(SemanticModel model, SyntaxNode site)
    {
        var (whole, name) = site.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == site => (access, access.Name),
            MemberBindingExpressionSyntax binding when binding.Name == site => (binding, binding.Name),
            _ => (site, site as SimpleNameSyntax),
        };

        return name is not null && whole.Parent is InvocationExpressionSyntax call && call.Expression == whole
            && model.GetSymbolInfo(call) is { Symbol: IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ReducedExtension or MethodKind.LocalFunction } method } called
            && method.Name == name.Identifier.ValueText
            ? called
            : model.GetSymbolInfo(site) is var info && info.Symbol is null && info.CandidateSymbols.IsEmpty && whole is ExpressionSyntax written && IsOfABound(whole)
                ? model.GetSpeculativeSymbolInfo(whole.SpanStart, written, SpeculativeBindingOption.BindAsExpression)
            : info;

        // A compiler answers of no name in the bound of a field's buffer (fixed byte data[Size]), though it binds each: asked of the same words there, it does.
        static bool IsOfABound(SyntaxNode name)
        {
            var bounds = Lengths.GetValue(name.SyntaxTree, LengthsOf);
            var next = Bisect.First(bounds.Count, at => bounds[at].End > name.SpanStart);
            return next < bounds.Count && bounds[next].Contains(name.Span);
        }

        static List<TextSpan> LengthsOf(SyntaxTree tree)
            => [.. Work.Each(tree.GetCompilationUnitRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax or FieldDeclarationSyntax or VariableDeclarationSyntax or VariableDeclaratorSyntax))
                .Where(node => node is BracketedArgumentListSyntax { Parent: VariableDeclaratorSyntax }).Select(bound => bound.Span)];
    }

    /// <summary>
    /// Whether <paramref name="symbol"/>, as its compilation declares it, is a member its compiler makes that is its type's, no
    /// declaration of its own, and that a call makes no value of: a record's Equals, its operators, a delegate's Invoke; not a
    /// constructor, nor a positional record's Deconstruct, which its parameter list declares.
    /// </summary>
    /// <param name="symbol">A declaration, as its compilation declares it.</param>
    internal static bool ItsTypes(ISymbol symbol) => MadeNoValue(symbol) && !DeconstructedBy(symbol).Any();

    /// <summary>Whether <paramref name="symbol"/> is a member its compiler makes of a type that a call makes no value of: not a constructor.</summary>
    private static bool MadeNoValue(ISymbol symbol)
        => symbol is { IsImplicitlyDeclared: true, ContainingType: not null } and not ITypeSymbol
            && symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor };

    /// <summary>What declares <paramref name="symbol"/>, a member its compiler makes, where it is a positional record's Deconstruct: the parameter list of each declaration of the record that has one, by its tree and where it begins; none of any other.</summary>
    private static IEnumerable<(SyntaxTree Tree, int At)> DeconstructedBy(ISymbol symbol)
    {
        if (symbol is not IMethodSymbol { Name: WellKnownMemberNames.DeconstructMethodName, ContainingType: { IsRecord: true } holder })
        {
            yield break;
        }

        foreach (var reference in holder.DeclaringSyntaxReferences)
        {
            Work.Step();

            if (reference.GetSyntax() is RecordDeclarationSyntax { ParameterList: { } list })
            {
                yield return (reference.SyntaxTree, list.SpanStart);
            }
        }
    }

    /// <summary>The type of <paramref name="value"/> as the code has it, before it is taken for another; one a conversion of its type's own makes is what that gives.</summary>
    /// <param name="value">A value.</param>
    internal static ITypeSymbol? Taken(IOperation value)
    {
        while (value is IConversionOperation { IsImplicit: true, OperatorMethod: null } converted)
        {
            Work.Step();
            value = converted.Operand;
        }

        return value.Type;
    }

    /// <summary>Each part of <paramref name="symbol"/>, a partial member's definition and its implementation, else itself.</summary>
    private static IEnumerable<ISymbol> PartsOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { PartialDefinitionPart: { } definition } method => [definition, method],
        IMethodSymbol { PartialImplementationPart: { } implementation } method => [method, implementation],
        IPropertySymbol { PartialDefinitionPart: { } definition } property => [definition, property],
        IPropertySymbol { PartialImplementationPart: { } implementation } property => [property, implementation],
        _ => [symbol],
    };

    /// <summary>
    /// Whether <paramref name="symbol"/>, a member, is run by code outside the repository whatever names it: one that
    /// overrides a member of code outside the repository (<see cref="CSharpBases.OverridesOutside"/>), or answers a member of an interface of such code for a type - its
    /// own, or one built on it that maps it, or one its type is built on that maps what it overrides
    /// (<see cref="CSharpBases.AnswersAnInterface"/>) - what runs it is whatever is handed a value of its type
    /// (<see cref="ExtractNode.WithHolder"/>).
    /// </summary>
    /// <param name="symbol">A member's symbol.</param>
    /// <param name="bases">What the bind's chains of bases answer: the members that answer such an interface's for a type of their own assembly, and those that override a member of such code, among them, each told once a bind.</param>
    internal static bool RunsByContract(ISymbol? symbol, CSharpBases bases)
    {
        if (symbol is IMethodSymbol or IPropertySymbol or IEventSymbol && (bases.OverridesOutside(symbol) || ExplicitlyAnswered(symbol).Any(Outside)))
        {
            return true;
        }

        // A static member answers an interface's static abstract or virtual member - an operator generic math calls - for
        // its type as an instance member answers an instance one.
        return symbol is { ContainingType: not null } && bases.AnswersAnInterface(symbol, outside: true);
    }

    /// <summary>
    /// Each member of an interface <paramref name="type"/>'s own base list names - each interface it lists, and each that one
    /// is built on, which its compiler maps again for it, each entered once through each one's own base list - that
    /// <paramref name="contracts"/> takes, with the member that answers it
    /// for the type as its compiler binds it (<c>ITypeSymbol.FindImplementationForInterfaceMember</c>), the type's own or a
    /// base's; none where none answers or the member answers itself. An interface a base maps and the type does not list again
    /// stays mapped as the base maps it, so it is told at the base, once - and a member that overrides the base's answer is
    /// told by what it overrides and the types that map that (<see cref="OverriddenOf"/>). The one walk of what a type's members answer
    /// (<see cref="CSharpAnswers"/>, <see cref="Binding.Dispatches"/>): a step each interface, each name of a base list
    /// and each member, so many types built on one that answers an interface of many members, and a type that lists a chain
    /// of interfaces whole, are walked in work linear in them. Of an interface, each member of one it is built on that a
    /// member of its own names (<see cref="ExplicitlyAnswered"/>).
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="contracts">Which interfaces are walked.</param>
    internal static IEnumerable<(ISymbol Asked, ISymbol Answer)> Mapped(INamedTypeSymbol type, Func<INamedTypeSymbol, bool> contracts)
    {
        // An interface answers a member of one it is built on by a member of its own that names it alone - a default
        // implementation -, never by a member it inherits: what one between answers is told at that one.
        if (type.TypeKind == TypeKind.Interface)
        {
            foreach (var member in type.GetMembers())
            {
                Work.Step();

                foreach (var asked in ExplicitlyAnswered(member))
                {
                    Work.Step();

                    if (asked.ContainingType is { } contract && contracts(contract))
                    {
                        yield return (asked, member);
                    }
                }
            }

            yield break;
        }

        // Each interface the base list names and each it is built on, through each one's own base list, depth first: each
        // entered once, however many of the others it is built on too.
        var listed = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var faces = new Stack<INamedTypeSymbol>(type.Interfaces.Reverse());

        while (faces.TryPop(out var contract))
        {
            Work.Step();

            if (!listed.Add(contract))
            {
                continue;
            }

            foreach (var inherited in contract.Interfaces.Reverse())
            {
                Work.Step();
                faces.Push(inherited);
            }

            if (!contracts(contract))
            {
                continue;
            }

            foreach (var member in contract.GetMembers())
            {
                Work.Step();

                if (type.FindImplementationForInterfaceMember(member) is { } answer && !SymbolEqualityComparer.Default.Equals(answer, member))
                {
                    yield return (member, answer);
                }
            }
        }
    }

    /// <summary>The members of interfaces <paramref name="member"/> names as what it answers by its own name (<c>void IRun.Run()</c>); none of any other.</summary>
    private static IEnumerable<ISymbol> ExplicitlyAnswered(ISymbol member)
        => member switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations,
            IPropertySymbol property => property.ExplicitInterfaceImplementations,
            IEventSymbol @event => @event.ExplicitInterfaceImplementations,
            _ => [],
        };

    /// <summary>
    /// Whether a call of <paramref name="member"/> may come to another member that answers or overrides it, as its compiler
    /// binds a call: an abstract or a virtual member - of an interface, a static one too - or an override its type does not seal.
    /// </summary>
    /// <param name="member">A declaration.</param>
    private static bool Dispatchable(ISymbol member)
        => member is IMethodSymbol or IPropertySymbol or IEventSymbol && (member.IsAbstract || member.IsVirtual || (member.IsOverride && !member.IsSealed));

    /// <summary>The member <paramref name="member"/> overrides; null where it overrides none.</summary>
    internal static ISymbol? OverriddenOf(ISymbol member)
        => member switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            _ => null,
        };

    /// <summary>The parts a part of a deconstruction's left side names in its parentheses, by place; null of one that names one variable.</summary>
    /// <param name="part">The left side whole, or a part of it.</param>
    internal static IReadOnlyList<SyntaxNode>? PartsOf(SyntaxNode? part) => part switch
    {
        ParenthesizedVariableDesignationSyntax designation => [.. designation.Variables],
        DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax designation } => [.. designation.Variables],
        TupleExpressionSyntax tuple => [.. tuple.Arguments.Select(argument => argument.Expression)],
        _ => null,
    };

    /// <summary>Whether <paramref name="symbol"/> is declared by no source the compilation reads: code outside the repository.</summary>
    internal static bool Outside(ISymbol symbol) => !symbol.Locations.Any(location => location.IsInSource);

    /// <summary>
    /// What marks each file of a project whose build for <paramref name="framework"/> is never kept for
    /// <paramref name="unkept"/>: said by its kind, so a path is named only where one is and a run of the build tool that did
    /// not tell this sync is told apart from what lasts - the one wording of each.
    /// </summary>
    /// <param name="framework">The build's target framework.</param>
    /// <param name="unkept">Why its listing is never kept, and of what kind.</param>
    internal static string Unwatched(string framework, CSharpUnkept unkept) => unkept.Kind switch
    {
        CSharpUnkeptKind.Path => $"its build for {framework} depends on what is at a path the tool cannot watch - {unkept.Why} - so what comes or goes there is not watched",
        CSharpUnkeptKind.Call => $"its build for {framework} depends on what a call answers that no state the tool keeps tells - {unkept.Why} - so what it answers is not watched",
        CSharpUnkeptKind.Run => $"its build for {framework} depends on what a run of its build tool did not tell this sync - {unkept.Why} - so it is not watched until a run tells it",
        _ => throw new ArgumentOutOfRangeException(nameof(unkept), unkept.Kind, "no such kind of a listing never kept"),
    };

    /// <summary>
    /// <paramref name="file"/>'s path from <paramref name="root"/> with forward separators, the root compared as the tree's file
    /// system compares paths (<paramref name="paths"/>, <see cref="FileSystem.PathCase.In"/>) - never as the system the tool runs on does;
    /// null where it is not below it.
    /// </summary>
    internal static string? PathOf(string root, string file, StringComparer paths)
    {
        if (file.Length == 0)
        {
            return null;
        }

        var full = Path.GetFullPath(file);
        var top = Path.GetFullPath(root);
        var prefix = Path.EndsInDirectorySeparator(top) ? top : top + Path.DirectorySeparatorChar;
        return full.Length > prefix.Length && paths.Equals(full[..prefix.Length], prefix) ? PathContainment.Forward(full[prefix.Length..]) : null;
    }

    /// <summary>
    /// <paramref name="file"/>'s path from <paramref name="root"/> (<see cref="PathOf(string, string, StringComparer)"/>) - the root's part compared by <paramref name="paths"/> -, where it is a file of
    /// <paramref name="repository"/>, as the listing spells it - the set's own element, under the comparer it is made with,
    /// so a source a build tool names in another case on a tree that compares paths without it is the listing's file; null
    /// where the repository's listing does not link it - what a build or a generator wrote, below the root or not. The one
    /// owner of which sources a binding takes as the repository's, and of the path it binds each by.
    /// </summary>
    internal static string? PathOf(string root, HashSet<string> repository, string file, StringComparer paths)
        => PathOf(root, file, paths) is { } path && repository.TryGetValue(path, out var listed) ? listed : null;

    /// <summary>
    /// <paramref name="first"/>, one build's read of a file, joined with <paramref name="other"/>, another build's - its own
    /// defines taking code the first's do not - through the one owner of how two readings of a text are one
    /// (<see cref="FileExtract.Joined"/>), so the file holds the union of what every build binds: each reference that is one
    /// in both - made where the same text is, which the compiler bound (by its syntax's place, length and kind, whichever
    /// build's tree read it), from the same node, of the same kind and name; two alike in all that, or each made at no syntax,
    /// are paired in the order each build made them - given every target either binds it to, each other reference of the
    /// other's added; each node with what either build says of it, and each edge, mark, value and flow either holds.
    /// </summary>
    private static Made Joined(Made first, Made other)
    {
        var sites = first.Sites.ToList();
        var at = new Dictionary<(QualifiedName From, string Kind, string Name, int Line, MadeAt? Site, int Order), int>();
        var pairs = new int?[other.Extract.References.Count];

        foreach (var (index, key) in Keys(first))
        {
            at.Add(key, index);
        }

        // The other's references the first holds none of are added in their order, each with where it is made.
        foreach (var (index, key) in Keys(other))
        {
            if (at.TryGetValue(key, out var held))
            {
                pairs[index] = held;
            }
            else
            {
                sites.Add(other.Sites[index]);
            }
        }

        return new Made(first.Extract.Joined(other.Extract, pairs), sites);

        // Each reference's place among the extract's, with what makes it one: its node, kind, name, line and site, and how
        // many alike in all of them the build made before it.
        static IEnumerable<(int Index, (QualifiedName, string, string, int, MadeAt?, int) Key)> Keys(Made made)
        {
            var alike = new Dictionary<(QualifiedName, string, string, int, MadeAt?), int>();

            for (var index = 0; index < made.Extract.References.Count; index++)
            {
                Work.Step();
                var reference = made.Extract.References[index];
                var site = made.Sites[index];
                var key = (reference.From, reference.Kind, reference.Name, reference.Line, site);
                var order = alike.TryGetValue(key, out var before) ? before : 0;
                alike[key] = order + 1;
                yield return (index, (reference.From, reference.Kind, reference.Name, reference.Line, site, order));
            }
        }
    }

    /// <summary>Where a syntax is in its file's text, whichever build's tree read it: its place, its length and its kind - where a reference is made, and with its tree a syntax's key (<see cref="SyntaxKey"/>).</summary>
    private readonly record struct MadeAt(int Start, int Length, int Kind)
    {
        public static MadeAt Of(SyntaxNode syntax) => new(syntax.SpanStart, syntax.Span.Length, syntax.RawKind);
    }

    /// <summary>One build's binding of a file, or builds' joined (<see cref="Joined(Made, Made)"/>): its extract, and where each of its references is made, by its place among them - none of one made at no syntax.</summary>
    private sealed record Made(FileExtract Extract, IReadOnlyList<MadeAt?> Sites);

    /// <summary>A syntax by its tree and where it is made in it (<see cref="MadeAt"/>): one key however often its node is asked for.</summary>
    private readonly record struct SyntaxKey(SyntaxTree Tree, MadeAt At)
    {
        public static SyntaxKey Of(SyntaxNode syntax) => new(syntax.SyntaxTree, MadeAt.Of(syntax));
    }

    /// <summary>A semantic model of <paramref name="tree"/>, given to <paramref name="made"/> as it is made: each the binder makes itself is made here.</summary>
    private static SemanticModel ModelOf(Compilation compilation, SyntaxTree tree, Action<SyntaxTree, object>? made)
    {
        var model = compilation.GetSemanticModel(tree);
        made?.Invoke(tree, model);
        return model;
    }

    /// <summary>
    /// The semantic model of each tree a compilation of the bind holds, by the tree, made once of the first compilation that
    /// holds it: what a constructor of another project's compilation gives a test framework's attribute is read by
    /// (<see cref="CSharpFixtureArguments"/>). Which compilation holds each tree is listed once, when a model
    /// is first asked: a bind that reads no such code lists none.
    /// </summary>
    private sealed class TreeModels(IReadOnlyList<CSharpCompiled> compiled, Action<SyntaxTree, object>? made)
    {
        private readonly Dictionary<SyntaxTree, SemanticModel> _models = [];
        private Dictionary<SyntaxTree, Compilation>? _holders;

        /// <summary>The model of <paramref name="tree"/> its compilation makes; null where no compilation of the bind holds it.</summary>
        public SemanticModel? Of(SyntaxTree tree)
            => _models.TryGetValue(tree, out var model) ? model
                : (_holders ??= Holders(compiled)).TryGetValue(tree, out var holder) ? _models[tree] = ModelOf(holder, tree, made)
                : null;

        private static Dictionary<SyntaxTree, Compilation> Holders(IReadOnlyList<CSharpCompiled> compiled)
        {
            var holders = new Dictionary<SyntaxTree, Compilation>();

            foreach (var compilation in compiled.Select(build => build.Compilation).OfType<CSharpCompilation>())
            {
                foreach (var tree in compilation.SyntaxTrees)
                {
                    Work.Step();
                    holders.TryAdd(tree, compilation);
                }
            }

            return holders;
        }
    }

    /// <summary>A file of the repository's a build compiles that the bind binds, its heads read: what its reading and its binding are made with.</summary>
    private sealed record Heading(string Path, CSharpCompiled Build, Compilation Compilation, SyntaxTree Tree, IReadOnlyList<ExtractDynamic> Partly, string? Without, OwnCode Owner)
    {
        /// <summary>What the tree is of the Razor file at the path, where its build's Razor generator wrote it; null of a C# file.</summary>
        public CSharpRazorTree? Razor { get; init; }
    }

    /// <summary>
    /// One build's read of one file of the repository's, and what its build is compiled without, said after a reference's error,; null where nothing.
    /// With them, the own code of the build's project - held here alone -, to which the binding
    /// of a source that is no file of the repository's adds what that source says (<see cref="Binding.AddOwn"/>).
    /// </summary>
    private sealed record Read(string Path, FileExtract Extract, CSharpReadSites Sites, string? Without, OwnCode? Own)
    {
        /// <summary>The own code of the source's project; a binding of a file of the repository's says nothing of any.</summary>
        public OwnCode Owner => Own ?? throw new InvalidOperationException($"'{Path}', a file of the repository's, says something of its project's own code");
    }

    /// <summary>
    /// What the bindings of one compilation's files, which run side by side, read of it, each once however many of them ask: each value a constructor of a
    /// type gives a member of it, and the assemblies it sees of each project of the repository's - never a semantic model, which
    /// holds each member it binds for as long as it lives (<see cref="CSharpReadSites.LetGo"/>).
    /// </summary>
    private sealed class CompilationReads
    {
        private readonly Lock _telling = new();

        /// <summary>The part that says each type asked of, told once a type (<see cref="Binding.SaidBy"/>); null of one no part declares.</summary>
        private readonly ConcurrentDictionary<INamedTypeSymbol, SyntaxReference?> _says = new(SymbolEqualityComparer.Default);

        /// <summary>The nodes of the repository that declare each declaration asked of, each once, told once a declaration (<see cref="Binding.DeclaredBy"/>): a type of many parts one node however many files hold them.</summary>
        private readonly ConcurrentDictionary<ISymbol, IReadOnlyList<string>> _declares = new(SymbolEqualityComparer.Default);

        /// <summary>What making a value of each type asked of runs before a constructor's own code (<see cref="Binding.InitializationOf"/>), told once a type, however many constructors it has.</summary>
        private readonly ConcurrentDictionary<INamedTypeSymbol, (string? Id, IReadOnlyList<ISymbol> Members)> _initializations = new(SymbolEqualityComparer.Default);

        /// <summary>What the first use of each type asked of runs of its declaration (<see cref="Binding.FirstUse"/>), told once a type, however many uses there are.</summary>
        private readonly ConcurrentDictionary<INamedTypeSymbol, IReadOnlyList<ISymbol>> _firstUses = new(SymbolEqualityComparer.Default);

        /// <summary>The part that says <paramref name="type"/>, as <paramref name="told"/> tells it once.</summary>
        public SyntaxReference? Says(INamedTypeSymbol type, Func<INamedTypeSymbol, SyntaxReference?> told) => Once(_says, type, told);

        /// <summary>The nodes that declare <paramref name="at"/>, as <paramref name="told"/> tells them once.</summary>
        public IReadOnlyList<string> Declares(ISymbol at, Func<ISymbol, IReadOnlyList<string>> told) => Once(_declares, at, told);

        /// <summary>What making a value of <paramref name="type"/> runs, as <paramref name="told"/> tells it once.</summary>
        public (string? Id, IReadOnlyList<ISymbol> Members) Initializations(INamedTypeSymbol type, Func<INamedTypeSymbol, (string? Id, IReadOnlyList<ISymbol> Members)> told) => Once(_initializations, type, told);

        /// <summary>What the first use of <paramref name="type"/> runs, as <paramref name="told"/> tells it once.</summary>
        public IReadOnlyList<ISymbol> FirstUses(INamedTypeSymbol type, Func<INamedTypeSymbol, IReadOnlyList<ISymbol>> told) => Once(_firstUses, type, told);

        /// <summary>What <paramref name="kept"/> holds of <paramref name="key"/>, told by whichever binding asks first while each other that asks waits: never told twice.</summary>
        private T Once<TKey, T>(ConcurrentDictionary<TKey, T> kept, TKey key, Func<TKey, T> told)
            where TKey : notnull
        {
            if (kept.TryGetValue(key, out var known))
            {
                return known;
            }

            lock (_telling)
            {
                return kept.TryGetValue(key, out known) ? known : kept[key] = told(key);
            }
        }
    }

    /// <summary>
    /// What one project's own code reaches, as the binding of each of its sources says it (<see cref="Binding.AddOwn"/>): the
    /// sources its builds compile that are no file of the repository's, whose declarations are no nodes.
    /// </summary>
    private sealed class OwnCode
    {
        private readonly List<ExtractDynamic> _marks = [];
        private readonly HashSet<ExtractDynamic> _marked = [];
        private readonly List<ExtractDynamic> _whole = [];
        private readonly List<ExtractEdge> _edges = [];
        private readonly HashSet<ExtractEdge> _said = [];
        private readonly SortedDictionary<string, ExtractBuiltType> _types = new(StringComparer.Ordinal);
        private readonly HashSet<(string Type, string Member, bool Makes)> _members = [];
        private readonly HashSet<string> _reach = new(StringComparer.Ordinal);

        /// <summary>The ids of the declarations of its own, which only it says anything of, and whether something other than what it says may lead on from each (<see cref="Declares"/>).</summary>
        private readonly Dictionary<string, bool> _declared = new(StringComparer.Ordinal);

        /// <summary>Whether a build of the project compiles a file of the repository's.</summary>
        public bool Written { get; set; }

        /// <summary>Holds that it reaches <paramref name="id"/>, whatever names it: a node of the repository's, or the id of a declaration only generated code declares.</summary>
        public void Reach(string id)
        {
            Work.Step();
            _reach.Add(id);
        }

        /// <summary>
        /// Holds that <paramref name="id"/> is a declaration only its own code declares, so what is said from it is said here
        /// alone; <paramref name="open"/> where what another file says may lead on from it too - a member a call of may come to
        /// another that answers or overrides it.
        /// </summary>
        public void Declares(string id, bool open)
        {
            Work.Step();
            _declared[id] = open || _declared.GetValueOrDefault(id);
        }

        /// <summary>Holds <paramref name="marks"/>, what a build of the project leaves bound in part: said of each file of the repository's it compiles, and of the project where it compiles none.</summary>
        public void Whole(IEnumerable<ExtractDynamic> marks) => _whole.AddRange(marks);

        /// <summary>
        /// Adds <paramref name="mark"/>, of the code of <paramref name="name"/>, once: at <paramref name="at"/>, the id of the
        /// declaration of its own whose code it is of alone, which what walks through that id meets; at the project where that is null.
        /// </summary>
        public void Mark(string name, ExtractDynamic mark, string? at = null)
        {
            Add(mark with { Line = 1, Node = at is null ? null : QualifiedName.Of(at), Why = $"in '{name}', which its build compiles and the graph holds no node of: {mark.Why}" });

            if (at is not null)
            {
                Declares(at, open: true);
            }
        }

        /// <summary>
        /// Says <paramref name="edge"/>, one end of which is a declaration only generated code declares, at the project's first
        /// line, once: however many of its builds, or of its code's places, say it.
        /// </summary>
        public void Say(ExtractEdge edge)
        {
            Work.Step();
            var said = edge with { Line = 1 };

            if (_said.Add(said))
            {
                _edges.Add(said);
            }
        }

        /// <summary>Holds <paramref name="type"/>, as one part of it says it, with what each other says: one is abstract, or a test type, where any part of it is.</summary>
        public void Holds(ExtractBuiltType type)
        {
            Work.Step();
            _types[type.Id] = _types.TryGetValue(type.Id, out var held)
                ? held with { RunsNone = held.RunsNone || type.RunsNone, Test = held.Test || type.Test }
                : type;
        }

        /// <summary>
        /// Says that <paramref name="type"/>, an id, leads to <paramref name="member"/>, a member of it only its own code declares that no call names: a constructor
        /// (<paramref name="makes"/>), which what is given the type runs - <see cref="CodeEdgeKinds.Instantiates"/> -, or one code outside the repository handed a
        /// value of the type runs, <see cref="CodeEdgeKinds.Uses"/>.
        /// </summary>
        public void Holds(string type, string member, bool makes)
        {
            Work.Step();

            if (_members.Add((type, member, makes)))
            {
                Say(new ExtractEdge(type, member, makes ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Uses, 1));
            }
        }

        /// <summary>Adds what <paramref name="other"/>, the own code one source of the project says, holds: as if each thing of it were said here, in its order.</summary>
        public void Add(OwnCode other)
        {
            other._marks.ForEach(Add);
            other._edges.ForEach(Say);
            _members.UnionWith(Work.Each(other._members));
            _reach.UnionWith(Work.Each(other._reach));

            foreach (var type in other._types.Values)
            {
                Holds(type);
            }

            foreach (var (id, open) in other._declared)
            {
                Declares(id, open);
            }
        }

        /// <summary>What it reaches, as the project's extract holds it; the files it is read of are said by whoever holds the tree's listing.</summary>
        public ExtractBuilt Built()
        {
            foreach (var mark in Written ? [] : _whole)
            {
                Add(mark);
            }

            var leading = Leading();
            var edges = _edges.Where(edge => leading(edge.To)).ToList();
            var types = Work.Each(_types.Values).Where(type => leading(type.Id)).ToList();

            return new ExtractBuilt(CSharpExtractor.Name, ExtractBuilt.InOrder(_reach.Where(leading)), [])
            {
                Dynamic = _marks.Count > 0 ? _marks : null,
                Edges = edges.Count > 0 ? edges : null,
                Types = types.Count > 0 ? types : null,
            };
        }

        /// <summary>
        /// Whether an id leads to anything: a node of the repository's, a declaration of another project's own code, which that
        /// one says; and of a declaration of its own, whether what it says from it comes to such an id, or to one something else
        /// may lead on from (<see cref="Declares"/>). An edge to one that leads to nothing - most of what a generator writes runs
        /// nothing but itself - leads no walk anywhere, so it is not said. Walked once, back from what leads, each edge once.
        /// </summary>
        private Func<string, bool> Leading()
        {
            bool Leads(string id) => id[0] != ' ' && (!_declared.TryGetValue(id, out var open) || open);

            // What code outside runs of a value of a type leads on from what makes one, though the constructor itself runs nothing.
            var into = Work.Each(_edges).Select(edge => (edge.To, edge.From))
                .Concat(Work.Each(_members).Select(member => member.Makes ? (To: $" {member.Type}", From: member.Member) : (To: member.Member, From: $" {member.Type}")))
                .ToLookup(edge => edge.To, edge => edge.From, StringComparer.Ordinal);
            var led = new HashSet<string>(StringComparer.Ordinal);
            var left = new Stack<string>(into.Select(to => to.Key).Where(Leads));

            while (left.TryPop(out var to))
            {
                foreach (var from in into[to])
                {
                    Work.Step();

                    if (!Leads(from) && led.Add(from))
                    {
                        left.Push(from);
                    }
                }
            }

            return id => Leads(id) || led.Contains(id);
        }

        private void Add(ExtractDynamic mark)
        {
            Work.Step();

            if (_marked.Add(mark))
            {
                _marks.Add(mark);
            }
        }
    }

    /// <summary>
    /// The binding of one read: its references' targets, what its bodies run that no reference names, its types' dispatches and
    /// its doubts;
    /// each use of a test framework's collection bound to the fixtures its compilation defines by that name or that type
    /// (<paramref name="collections"/>);
    /// each member a test's data attribute names bound to what its framework finds as it runs (<paramref name="sources"/>);
    /// each unit of the repository's assemblies (<paramref name="assemblies"/>); what every binding of its
    /// compilation's files reads of it once (<paramref name="once"/>). Of a source that is no file of the repository's
    /// (<paramref name="owning"/>), what it reaches is added to its project's own code, the read's
    /// (<see cref="Read.Owner"/>, <see cref="AddOwn"/>); false for one that is.
    /// </summary>
    private sealed partial class Binding(Read read, CodeText text, string root, CSharpSourced sourced, CSharpAssemblies assemblies, CompilerIds declared, IReadOnlyDictionary<(Compilation Compilation, CollectionKey Key), List<string>> collections, CSharpDataSources sources, CompilationReads once, Dictionary<IAssemblySymbol, CSharpAcross> across, bool owning = false)
    {
        /// <summary>Each tree's path from the root, once asked; null for one below no root.</summary>
        private readonly Dictionary<SyntaxTree, string?> _paths = [];

        /// <summary>
        /// The nodes that declare each local function asked of (<see cref="DeclaredBy"/>). Only the code of the file that writes one names it, and the
        /// symbol of one written in a lambda holds the model that lambda is bound by, with all the compiler bound of the file: kept for the compilation
        /// (<see cref="CompilationReads"/>), it would hold that until the bind ends.
        /// </summary>
        private readonly Dictionary<ISymbol, IReadOnlyList<string>> _locals = new(SymbolEqualityComparer.Default);

        /// <summary>The nodes of each declaration of another compiler's asked of, and whether it is its type's (<see cref="NodesAcross"/>).</summary>
        private readonly Dictionary<ISymbol, (IReadOnlyList<string> Nodes, bool ItsTypes)> _across = new(SymbolEqualityComparer.Default);

        private readonly SemanticModel _model = read.Sites.Model;
        private readonly CSharpFileErrors _errors = new(read.Sites.Model);
        private readonly CSharpMakers _makers = CSharpMakers.Of(read.Sites.Model.Compilation);
        private readonly Dictionary<SyntaxKey, QualifiedName> _declarations = Keyed(read.Sites.Declarations);

        /// <summary>The node whose code each syntax met is (<see cref="FromOf"/>), by the syntax: each told once.</summary>
        private readonly Dictionary<SyntaxNode, QualifiedName?> _from = [];

        private readonly List<ExtractReference> _references = [.. read.Extract.References];

        /// <summary>The syntax each reference the binding adds is made at, by its place among the references.</summary>
        private readonly Dictionary<int, SyntaxNode> _madeAt = [];

        /// <summary>
        /// Where each reference of the binding (<see cref="Bound"/>) is made, by its place among them: the syntax its reader
        /// said, else the one the binding added it at; none of one made at no syntax (<see cref="Joined(Made, Made)"/>).
        /// </summary>
        public IReadOnlyList<MadeAt?> Sites()
        {
            var sites = new List<MadeAt?>(_references.Count);

            for (var index = 0; index < _references.Count; index++)
            {
                Work.Step();
                sites.Add(read.Sites.References.TryGetValue(index, out var site) || _madeAt.TryGetValue(index, out site) ? MadeAt.Of(site) : null);
            }

            return sites;
        }
        private readonly List<ExtractDynamic> _doubts = [];
        private readonly List<ExtractEdge> _edges = [];
        private readonly HashSet<(string From, string Target)> _reached = [];

        /// <summary>The constructors runs no word writes reach (<see cref="Implies"/>), by the node and whether it chains to it, each once.</summary>
        private readonly HashSet<(string From, string Target, bool Chains)> _implied = [];
        private readonly HashSet<(int Line, string Kind, QualifiedName? Node)> _doubted = [.. read.Extract.Dynamic.Select(mark => (mark.Line, mark.Kind, mark.Node))];

        /// <summary>The bound extract of the read: a file of the repository's.</summary>
        /// <param name="set">Each parameter a generator's code sets on a component by its name's text, of a Razor file: a use of it, though no name is bound to it.</param>
        /// <param name="parameters">The parameters of the bind's components.</param>
        public FileExtract Bound(IReadOnlyList<CSharpRazorSet> set, CSharpRazorParameters parameters)
        {
            BindAll();

            foreach (var given in set)
            {
                Work.Step();

                if (FromOf(given.At) is { } from && parameters.Of(_model.GetTypeInfo(given.Component).Type, given.Name) is { } parameter && OwnTargetsOf(parameter).ToList() is { Count: > 0 } targets)
                {
                    _madeAt[_references.Count] = given.At;
                    _references.Add(new ExtractReference(from, CodeEdgeKinds.Uses, NameOf(parameter), LineOf(given.At)) { Targets = targets });
                }
            }

            return read.Extract with
            {
                Nodes = _initializes.Count == 0 ? read.Extract.Nodes
                    : [.. Work.Each(read.Extract.Nodes).Select(node => node.Initialized && _initializes.TryGetValue(node.Id, out var binds) && binds.Count > 0 ? node with { InitializedBy = [.. binds] } : node)],
                References = _references,
                Bound = true,
                Edges = _edges.Count > 0 ? _edges : null,
                Dynamic = [.. read.Extract.Dynamic, .. _doubts, .. _finders],
            };
        }

        /// <summary>
        /// Adds what the source says to its project's own code. Of each declaration of it no file of the repository's writes, what
        /// that declaration's own code names - a node of the repository's, another such declaration by its id - an edge each from its
        /// id (<see cref="Say"/>), never what that one names in turn, so a project's sources are bound in work linear in them and a
        /// cycle of them is only edges; of a type, with what making one runs (<see cref="Makings"/>); of a member, or a type, a file of the
        /// repository's declares a part of, from the id this part of it is said by, which that file's node leads to (<see cref="Said"/>). Of each member, the
        /// type that declares it leads to it where it makes a value of that, or code outside the repository handed one runs it
        /// (<see cref="HeldBy"/>) - so a walk goes on to that type, and what makes or names it, never to every test of the project. And what the project reaches whatever
        /// names it: a type or a member run for the whole of it (<see cref="RunUnnamed"/>), and what code of no declaration names - an attribute of the assembly's. Then each mark of its code but one of code no build of it reads. Each type is
        /// held too as its node says it (<see cref="ExtractBuiltType"/>), for no file of the graph's holds that node.
        /// </summary>
        public void AddOwn()
        {
            BindAll();

            for (var index = 0; index < _references.Count; index++)
            {
                var reference = _references[index];
                var owner = OwnerOf(reference.From, read.Sites.References.TryGetValue(index, out var site) || _madeAt.TryGetValue(index, out site) ? site : null);

                foreach (var target in reference.SureTargets())
                {
                    Work.Step();

                    if (!CodeGraphOutside.Is(target))
                    {
                        Names(owner, reference.Kind, target, !reference.MakesNone && HandsType(site));
                    }
                }
            }

            foreach (var (from, (node, syntax)) in Declared())
            {
                Work.Step();

                // A delegate's type and each member its compiler makes of it are its project's own, and run nothing by themselves.
                if (syntax is DelegateDeclarationSyntax && _model.GetDeclaredSymbol(syntax) is INamedTypeSymbol handler && Unwritten(handler))
                {
                    foreach (var made in Work.Each<ISymbol>([handler, .. handler.GetMembers()]))
                    {
                        read.Owner.Declares(IdOf(made), open: false);
                    }

                    continue;
                }

                if (syntax is TypeDeclarationSyntax && _model.GetDeclaredSymbol(syntax) is INamedTypeSymbol type && Unwritten(type))
                {
                    read.Owner.Holds(new ExtractBuiltType(
                        IdOf(type),
                        [.. Around(type).Reverse().Select(one => one.MetadataName)],
                        type.ContainingNamespace is { IsGlobalNamespace: false } scope ? scope.ToDisplayString() : null)
                    {
                        RunsNone = node.RunsNone,
                        Test = node.Test,
                    });

                    if (RunUnnamed(node))
                    {
                        read.Owner.Reach(IdOf(type));
                    }
                }

                if (OwnerOf(from, null) is not { } member || member is ITypeSymbol || !Unwritten(member) || node.SubKind == CodeSubKinds.Delegate || _model.GetDeclaredSymbol(syntax) is not { } symbol
                    || !SymbolEqualityComparer.Default.Equals(Declaration(symbol), member))
                {
                    continue;
                }

                var id = IdOf(member);
                read.Owner.Declares(id, Dispatchable(member));

                if (RunUnnamed(node))
                {
                    read.Owner.Reach(id);
                }

                HeldBy(member.ContainingType, member, node.WithHolder);
            }

            // An edge of its types is said as it is, so a call of an end of it bound in any project joins it: one a type it
            // declares maps a written member to a written answer by among them.
            foreach (var edge in _edges)
            {
                Work.Step();
                read.Owner.Say(edge);
            }

            foreach (var mark in read.Extract.Dynamic.Where(mark => !mark.Unread).Concat(_doubts).Concat(_finders))
            {
                read.Owner.Mark(read.Path, mark, mark.Node is { } node ? MarkedAt(node, null) : null);
            }

            foreach (var (syntax, why) in _codeless)
            {
                read.Owner.Mark(read.Path, new ExtractDynamic(1, why, CodeGraphResolverMarks.Unplaced), FromOf(syntax) is { } from ? MarkedAt(from, syntax) : null);
            }
        }

        /// <summary>
        /// Says that <paramref name="type"/>, by each node of the repository that declares it or its id, leads to <paramref name="member"/>, one only generated code declares, where
        /// it is a constructor or, as <paramref name="with"/> says, one code outside the repository that is handed a value of the type runs
        /// (<see cref="OwnCode.Holds(string, string, bool)"/>). Any other member is run by what names it, or by a call of what it answers for, each an edge of its own.
        /// </summary>
        private void HeldBy(INamedTypeSymbol? type, ISymbol member, bool with)
        {
            var makes = member is IMethodSymbol { MethodKind: MethodKind.Constructor };

            // A static constructor is run by what first uses its type, each use of which names it.
            if (type is null || !(makes || with) || member is IMethodSymbol { MethodKind: MethodKind.StaticConstructor })
            {
                return;
            }

            foreach (var holder in OwnTargetsOf(type))
            {
                read.Owner.Holds(holder, IdOf(member), makes);
            }
        }

        /// <summary><paramref name="type"/>, then each type it is declared in, innermost first.</summary>
        private static IEnumerable<INamedTypeSymbol> Around(INamedTypeSymbol type)
        {
            for (var at = type; at is not null; at = at.ContainingType)
            {
                yield return at;
            }
        }

        /// <summary>
        /// The id a mark of the code of the node <paramref name="from"/> stands at (<see cref="OwnCode.Mark"/>): the member's whose code
        /// it is, or the type's whose head it is (<see cref="OwnerOf"/>), which every walk to that code goes through; null, the project, for one of no
        /// declaration, which the project reaches whatever names it.
        /// </summary>
        private string? MarkedAt(QualifiedName from, SyntaxNode? site) => OwnerOf(from, site) is { } owner ? Said(owner) : null;

        /// <summary>
        /// The id what generated code says of <paramref name="owner"/> (<see cref="OwnerOf"/>) is said from: its own; and, of one a file of the
        /// repository's declares a part of too, the id this code of it is told by, which each node that declares it leads to - so what
        /// runs or names that node reaches what a generator wrote of it, and no other code of the project does.
        /// </summary>
        private string Said(ISymbol owner)
        {
            var id = IdOf(owner);

            if (!Unwritten(owner))
            {
                read.Owner.Declares(id, open: false);

                foreach (var node in DeclaredBy(owner))
                {
                    Say(node, id, owner is ITypeSymbol ? CodeEdgeKinds.References : CodeEdgeKinds.Calls);
                }
            }

            return id;
        }

        /// <summary>Of a project's own code, each part its compiler gives none of the code of, with why (<see cref="Bodies"/>).</summary>
        private readonly List<(SyntaxNode Syntax, string Why)> _codeless = [];

        /// <summary>The declaration each node of the source is the code of (<see cref="OwnerOf"/>), told once.</summary>
        private readonly Dictionary<QualifiedName, ISymbol?> _owners = [];

        /// <summary>Whether each syntax of a type's head met is of what its primary constructor gives its base (<see cref="OwnerOf"/>), told once.</summary>
        private readonly Dictionary<SyntaxNode, bool> _chained = [];

        /// <summary>Each node of the source as its reader made it, with the syntax that declares it (<see cref="Declared"/>); null until asked.</summary>
        private Dictionary<QualifiedName, (ExtractNode Node, SyntaxNode Syntax)>? _read;

        /// <summary>What the id of a type of the source's own project that only generated code declares begins with.</summary>
        private string? _ownTypes;

        /// <summary>Each node of the source as its reader made it, with the syntax that declares it, made once.</summary>
        private Dictionary<QualifiedName, (ExtractNode Node, SyntaxNode Syntax)> Declared()
        {
            if (_read is null)
            {
                var nodes = read.Extract.Nodes.ToDictionary(node => node.Id);
                _read = [];

                foreach (var (syntax, id) in read.Sites.Declarations)
                {
                    Work.Step();

                    if (nodes.TryGetValue(id, out var node))
                    {
                        _read.TryAdd(id, (node, syntax));
                    }
                }
            }

            return _read;
        }

        /// <summary>
        /// Of a source that is no file of the repository's, the declaration only generated code declares
        /// (<see cref="Unwritten"/>), or that a file of the repository's declares a part of (<see cref="Said"/>), whose code the code of the node <paramref name="from"/> is: the type or the member the node is, or
        /// the nearest around a lambda or a local function; the primary constructor where <paramref name="site"/>, of a type's head, is what
        /// that constructor gives its base. Null where none is: code in no declaration.
        /// </summary>
        private ISymbol? OwnerOf(QualifiedName from, SyntaxNode? site)
        {
            var met = new List<QualifiedName>();
            ISymbol? owner = null;

            for (QualifiedName? at = from; at is not null;)
            {
                if (_owners.TryGetValue(at, out owner))
                {
                    break;
                }

                Work.Step();
                met.Add(at);

                if (!Declared().TryGetValue(at, out var made))
                {
                    break;
                }

                if (_model.GetDeclaredSymbol(made.Syntax) is { } symbol and not IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
                {
                    owner = Declaration(symbol) is { } declaration && (Unwritten(declaration) || DeclaredBy(declaration).Count > 0) ? declaration : null;
                    break;
                }

                at = made.Node.Parent;
            }

            foreach (var each in met)
            {
                _owners[each] = owner;
            }

            return owner is INamedTypeSymbol type && site is not null && GivesBase(site) ? type.InstanceConstructors.FirstOrDefault(IsPrimary) ?? owner : owner;
        }

        /// <summary>Whether <paramref name="site"/>, of a type's head, is what its primary constructor gives its base: the call, or an argument of it.</summary>
        private bool GivesBase(SyntaxNode site)
        {
            var met = new List<SyntaxNode>();
            var gives = false;

            for (var at = site; at is not null and not TypeDeclarationSyntax; at = at.Parent)
            {
                if (_chained.TryGetValue(at, out gives))
                {
                    break;
                }

                Work.Step();
                met.Add(at);

                // The type the base list names is the type's: its call and the arguments of it are the constructor's.
                if (at is PrimaryConstructorBaseTypeSyntax or ArgumentListSyntax { Parent: PrimaryConstructorBaseTypeSyntax })
                {
                    gives = true;
                    break;
                }

                if (at is BaseListSyntax or TypeSyntax { Parent: BaseTypeSyntax })
                {
                    break;
                }
            }

            foreach (var each in met)
            {
                _chained[each] = gives;
            }

            return gives;
        }

        /// <summary>Whether <paramref name="constructor"/> is a primary one, which its type's head declares.</summary>
        private static bool IsPrimary(IMethodSymbol constructor)
            => !constructor.IsImplicitlyDeclared && constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is TypeDeclarationSyntax);

        /// <summary>
        /// Says that the code of <paramref name="owner"/> (<see cref="OwnerOf"/>) names <paramref name="target"/> as a reference of
        /// <paramref name="kind"/> does: an edge of that kind from its id (<see cref="Said"/>); the project reaching it, where there is none. A type of the same project's only
        /// generated code declares stands for every member of it, each of which is judged by itself (<see cref="AddOwn"/>), so it is
        /// named by what is built on it, and by what hands the type itself on (<paramref name="hands"/>) - a <c>typeof</c>, a type argument -, for what is given it may make one or call any member of it. What an override overrides it never runs, and a
        /// call of that comes to the override by the edge that says so (<see cref="Dispatches"/>): nothing is said of it.
        /// </summary>
        private void Names(ISymbol? owner, string kind, string target, bool hands = false)
        {
            var own = target.StartsWith(_ownTypes ??= CodeGraphGeneratedMember.Of(read.Sites.Units.Of(_model.Compilation.Assembly), "T:"), StringComparison.Ordinal);

            if (kind is CodeEdgeKinds.Overrides or CodeEdgeKinds.Spells || (own && !hands && kind is not (CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements)))
            {
                return;
            }

            if (owner is null)
            {
                read.Owner.Reach(target);
                return;
            }

            Say(_given.GetValueOrDefault(owner) ?? Said(owner), target, kind);
        }

        /// <summary>Whether the name at <paramref name="site"/> hands a type itself on: it stands in a <c>typeof</c>, or in a type argument.</summary>
        private static bool HandsType(SyntaxNode? site)
        {
            for (var at = site; at is TypeSyntax or TypeArgumentListSyntax; at = at.Parent)
            {
                if (at is TypeArgumentListSyntax || at.Parent is TypeOfExpressionSyntax)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Says an edge of <paramref name="kind"/> from the declaration <paramref name="from"/>, an id, to <paramref name="to"/>, where that is another; where <paramref name="initializes"/>, the run of an initializer alone.</summary>
        private void Say(string from, string to, string kind, bool initializes = false)
        {
            if (from != to)
            {
                read.Owner.Say(new ExtractEdge(from, to, kind, 1) { Initializes = initializes });
            }
        }

        /// <summary>
        /// What making a value of <paramref name="type"/>, one only generated code declares, runs, which no code of
        /// it says, each an edge from an id. The type leads to each constructor (<see cref="HeldBy"/>): code given the type alone - an activator, a container, a generic - runs one by no word of it. A member its compiler makes that is no constructor - a record's <c>ToString</c>,
        /// <c>PrintMembers</c>, <c>Deconstruct</c>, <c>Equals</c> - names the type, and of a record's each value it reads (<see cref="RecordReads"/>), for its compiler gives none of its code. A constructor calls what it runs before its own code (<see cref="Constructs"/>), and is built on each written base and each interface its type is, so what makes a value of a type
        /// built on one makes a value of that one. A static member's initializer is run by what reads the member, and what a static
        /// constructor runs is said where it is written (<see cref="FirstRuns"/>). A record's copy constructor runs nothing but the copy.
        /// </summary>
        private void Makings(INamedTypeSymbol type)
        {
            if (!Unwritten(type))
            {
                return;
            }

            var id = IdOf(type);
            read.Owner.Declares(id, open: false);
            var (whole, initialized) = InitializationOf(type);

            if (whole is not null)
            {
                read.Owner.Declares(whole, open: false);
                Calls(whole, initialized);
                BuiltOn(whole);
            }

            foreach (var member in type.GetMembers())
            {
                Work.Step();

                // An accessor and a property's own field are the property's.
                if (Declaration(member) is not { } at || !SymbolEqualityComparer.Default.Equals(at, member))
                {
                    continue;
                }

                var its = IdOf(at);
                read.Owner.Declares(its, Dispatchable(at));

                switch (at)
                {
                    case IMethodSymbol { MethodKind: MethodKind.Constructor } made:
                        if (made.IsImplicitlyDeclared && IsCopy(made))
                        {
                            break;
                        }

                        HeldBy(type, made, with: false);
                        Constructs(made, its);

                        // Where the initialization is named as a whole, each is built on what that is, said once.
                        if (whole is not null && !made.IsImplicitlyDeclared)
                        {
                            Say(its, whole, CodeEdgeKinds.Inherits);
                        }
                        else
                        {
                            BuiltOn(its);
                        }

                        break;

                    case { IsImplicitlyDeclared: true } and not ITypeSymbol:
                        Say(its, id, CodeEdgeKinds.References);

                        foreach (var to in at is IMethodSymbol of ? RecordReads(of) : [])
                        {
                            Work.Step();
                            Say(its, to, CodeEdgeKinds.Calls);
                        }

                        break;
                }
            }

            foreach (var (from, to) in StructureReads(type))
            {
                Work.Step();
                read.Owner.Declares(from, open: false);
                Say(from, to, CodeEdgeKinds.Calls);
            }

            // Says of from, an id, that it makes a value of each written base and each interface the type is built on.
            void BuiltOn(string from)
            {
                // A base only generated code declares is built through its own constructor, which this one chains to.
                if (type.BaseType is { } on && !Unwritten(on.OriginalDefinition))
                {
                    foreach (var target in OwnTargetsOf(on))
                    {
                        Say(from, target, CodeEdgeKinds.Inherits);
                    }
                }

                foreach (var target in type.Interfaces.SelectMany(OwnTargetsOf))
                {
                    Work.Step();
                    Say(from, target, CodeEdgeKinds.Implements);
                }
            }
        }

        /// <summary>
        /// Says what the constructor <paramref name="made"/>, one only generated code declares, whose id is <paramref name="its"/>,
        /// runs before its own code, whoever writes its type: what its type's first use runs, and what runs before its own code
        /// (<see cref="Before"/>), or, of one its compiler makes, what making one by its head runs (<see cref="Making"/>); and, of a
        /// primary one, the constructor of its base no code says it chains to (<see cref="Chainable"/>). The one owner of it.
        /// </summary>
        private void Constructs(IMethodSymbol made, string its)
        {
            var type = made.ContainingType;
            Calls(its, FirstUsed(made));

            if (InitializationOf(type).Id is { } whole && !made.IsImplicitlyDeclared && !Hands(made))
            {
                Say(its, whole, CodeEdgeKinds.Calls);
                Calls(its, IsPrimary(made) ? Chainable(type) : []);
                return;
            }

            Calls(its, made.IsImplicitlyDeclared ? Making(type) : IsPrimary(made) ? [.. Before(made), .. Chainable(type)] : Before(made));
        }

        /// <summary>
        /// Says what each constructor this source, one of a project's own code, declares of a type written code declares a part of
        /// runs before its own code (<see cref="Constructs"/>): one it writes, and the primary one a head it writes declares. Of a
        /// type only such code declares, each is said with the type (<see cref="Makings"/>). The type leads to each (<see cref="HeldBy"/>): code given the type alone - a container it is registered with, a generic that makes one - may run any of them.
        /// </summary>
        private void Constructed()
        {
            foreach (var syntax in read.Sites.Declarations.Keys)
            {
                Work.Step();

                var constructor = syntax switch
                {
                    ConstructorDeclarationSyntax => _model.GetDeclaredSymbol(syntax) as IMethodSymbol,
                    TypeDeclarationSyntax { ParameterList: not null } head => (_model.GetDeclaredSymbol(head) as INamedTypeSymbol)?.InstanceConstructors.FirstOrDefault(IsPrimary),
                    _ => null,
                };

                if (constructor is { MethodKind: MethodKind.Constructor } made && Unwritten(made) && !Unwritten(made.ContainingType))
                {
                    var its = IdOf(made);
                    read.Owner.Declares(its, open: false);
                    HeldBy(made.ContainingType, made, with: false);
                    Constructs(made, its);
                }
            }
        }

        /// <summary>
        /// Says a call of each declaration <paramref name="runs"/> are from the declaration <paramref name="from"/>, an id: of a field
        /// or a property, the run of its initializer, which no code writes (<see cref="ExtractEdge.Initializes"/>).
        /// </summary>
        private void Calls(string from, IEnumerable<ISymbol> runs)
        {
            foreach (var ran in runs)
            {
                foreach (var target in OwnTargetsOf(ran))
                {
                    Work.Step();
                    Say(from, target, CodeEdgeKinds.Calls, IsHeld(ran));
                }
            }
        }

        /// <summary>Whether <paramref name="ran"/>, among what making a value runs, is what that value holds: a field or a property, of which its initializer alone is run.</summary>
        private static bool IsHeld(ISymbol ran) => ran is IFieldSymbol or IPropertySymbol;

        /// <summary>Whether something runs or takes up what <paramref name="node"/> is, whatever names it, for the project as a whole: an entry, a test, a module's initializer, what is run around every test.</summary>
        private static bool RunUnnamed(ExtractNode node) => node.Entry || node.Test || node.Listed is not null || node.WithProject;

        /// <summary>Of a project's own code, adds <paramref name="symbol"/>, which something runs whatever names it, to what the project reaches: each node of the repository's it is, or its id where only such code declares it.</summary>
        private void Run(ISymbol symbol)
        {
            foreach (var target in owning ? OwnTargetsOf(symbol) : [])
            {
                Names(null, CodeEdgeKinds.Uses, target);
            }
        }

        /// <summary>Binds the read: its references, what its bodies run, its types' dispatches and initializations, and what its classes run of another project's tests.</summary>
        private void BindAll()
        {
            foreach (var (index, site) in read.Sites.References)
            {
                Work.Step();

                var asked = read.Sites.Sources.TryGetValue(index, out var source) ? sources.Find(source) : (CSharpDataFound?)null;
                var reference = BindAt(site, _references[index], read.Sites.Symbols.GetValueOrDefault(index) ?? asked?.Found);

                // What a data source only may find, or only may name, is said so: shown there, and no link.
                IReadOnlyList<string> perhaps = read.Sites.Perhaps.Contains(index) ? reference.Targets!
                    : asked is { } finds ? [.. finds.Perhaps.SelectMany(TargetsOf).Distinct(StringComparer.Ordinal).Intersect(reference.Targets!, StringComparer.Ordinal)]
                    : [];

                _references[index] = reference = perhaps.Count > 0 ? reference with { Perhaps = perhaps } : reference;

                if (reference is { Kind: CodeEdgeKinds.References, MakesNone: false } or { Kind: CodeEdgeKinds.Instantiates })
                {
                    _makes.UnionWith(reference.SureTargets().Select(target => (reference.From.Whole(), target)));
                }

                // What only a nameof names is reached by none of it.
                foreach (var target in reference.Kind == CodeEdgeKinds.Spells ? [] : reference.SureTargets())
                {
                    _reached.Add((reference.From.Whole(), target));
                }
            }

            // A use is bound to the fixtures of its collection; a type that defines none is the collection itself, as the
            // framework makes one of it.
            // Which of several its framework takes nothing read says - a class says one collection, a name one definition - so
            // each of them only may be the one.
            var saying = read.Sites.Collected.Where(one => one.Value is not null).ToLookup(one => _references[one.Key].From, one => one.Value!);

            foreach (var (index, said) in read.Sites.Collected)
            {
                Work.Step();

                IReadOnlyList<string> targets = said is null ? []
                    : collections.TryGetValue((_model.Compilation, said), out var fixtures) ? fixtures
                    : said.Type is { } type ? [.. OwnTargetsOf(type)]
                    : [];
                var several = targets.Count > 0 && ((said!.Type is null && targets.Distinct(StringComparer.Ordinal).Skip(1).Any()) || saying[_references[index].From].Any(other => !other.Equals(said)));

                _references[index] = _references[index] with { Targets = targets, Perhaps = several ? targets : null };
            }

            Bodies();
            Dispatches();
            Initializers();
            FirstRuns();
            RunsAcross();
        }

        /// <summary>
        /// The reference <paramref name="reference"/>, made at <paramref name="site"/>, bound - to what the compiler binds there,
        /// or the symbols its reader found it is of (<paramref name="given"/>), of the kind that says what it does with them
        /// (<see cref="KindOf"/>); to none, and a doubt with the compiler's words - and each project of the repository its build
        /// is compiled without, with why - where it cannot be bound (<see cref="CannotBind"/>):
        /// what it names the graph cannot bind, never code outside the repository.
        /// </summary>
        private ExtractReference BindAt(SyntaxNode site, ExtractReference reference, IReadOnlyList<ISymbol>? given)
        {
            SymbolInfo? told = null;
            var symbols = given ?? SymbolsAt(site, reference, out told).ToList();

            if (symbols.Count == 0)
            {
                CannotBind(site, reference.Name, told);
            }

            // A making by a constructor only generated code declares names it, for its code says what making one runs: of a type
            // only such code declares, it alone, never the type, which stands for all its members; of a type written code declares
            // a part of, with the type, a value of which it makes.
            if (MakingAt(site) is { } making && Declaration(making) is { } made && Unwritten(made))
            {
                symbols = Unwritten(made.ContainingType) ? [making] : [.. symbols.Where(symbol => !SymbolEqualityComparer.Default.Equals(symbol, making)), making];
            }

            foreach (var symbol in Spelt(site) ? [] : symbols)
            {
                Initializes(reference.From, symbol, reference.Line, site);
            }

            var targets = symbols.SelectMany(TargetsOf).Distinct(StringComparer.Ordinal).ToList();

            if (targets.Count == 0 && symbols.Select(UnplacedIn).FirstOrDefault(path => path is not null) is { } unplaced)
            {
                Doubt(site, $"the compiler binds '{reference.Name}' to a declaration of {unplaced} the graph holds no node of", CodeGraphResolverMarks.Unplaced);
            }

            // A name a nameof writes is a text its compiler makes: it runs nothing and makes nothing.
            if (Spelt(site))
            {
                return reference with { Kind = CodeEdgeKinds.Spells, Targets = targets };
            }

            // A pattern that is a name alone reads as a value until its compiler binds it to a type; what a static member is
            // named on is used, and no value of it made.
            var typed = targets.Count > 0 && symbols.All(symbol => symbol is ITypeSymbol) && !_makers.Makes(_model, site);

            // A structure's value comes to be without a constructor in an array and by a default, and by no other than that of no parameter where it is handed to what makes one.
            if (targets.Count > 0 && KindOf(reference.Kind, symbols) == CodeEdgeKinds.References && symbols is [INamedTypeSymbol { TypeKind: TypeKind.Struct } structure] && (!typed || CSharpMakers.Holds(site)))
            {
                var come = MadeOf(reference with { Targets = targets }, structure);
                return CSharpMakers.Holds(site) ? come with { Constructor = [targets[0]] } : come;
            }

            return reference with
            {
                Kind = typed && !CSharpMakers.NamedOn(site) ? CodeEdgeKinds.References : KindOf(reference.Kind, symbols),
                Targets = targets,
                Constructor = owning ? null : ConstructorAt(site),
                MakesNone = typed,
            };
        }

        /// <summary>
        /// The constructor the code at <paramref name="site"/> runs as its compiler binds it, where it makes a value or is a
        /// constructor's call of another - a <c>new</c> of the type it names or of the type its target says, a constructor's
        /// initializer, a primary constructor's call of its base's; of a <c>with</c>, the copy constructor code writes that it
        /// runs, else the one its compiler makes (<see cref="CopiesOf"/>) - (<see cref="ExtractReference.Constructor"/>): the ids of what
        /// it is (<see cref="TargetsOf"/>); of an attribute of a class of the repository's, the constructor it makes its value by; none where the compiler binds none - an argument list it cannot bind, a <c>dynamic</c>
        /// one; null where the site runs no constructor - a delegate a <c>new</c> makes of a function runs none.
        /// </summary>
        private IReadOnlyList<string>? ConstructorAt(SyntaxNode site)
        {
            if (site is WithExpressionSyntax with)
            {
                return read.Sites.CopyOf(with) is { } record && CopiesOf(record) is var (made, written) && (written ?? made) is { } runs
                    ? [.. TargetsOf(runs).Distinct(StringComparer.Ordinal)]
                    : [];
            }

            // An attribute makes a value of its class: said of a class of the repository's alone, whose constructor its arguments are given.
            if (site is AttributeSyntax attribute)
            {
                return read.Sites.MakesAttribute(attribute) && _model.GetSymbolInfo(attribute).Symbol is { } made
                    ? [.. TargetsOf(made).Distinct(StringComparer.Ordinal)]
                    : null;
            }

            return MakingSite(site) is not { } making ? null
                : _model.GetSymbolInfo(making).Symbol switch
                {
                    IMethodSymbol { MethodKind: MethodKind.Constructor } constructor => [.. TargetsOf(constructor).Distinct(StringComparer.Ordinal)],
                    null => [],
                    _ => null,
                };
        }

        /// <summary>The code at <paramref name="site"/>, a reference's, that makes a value or is a constructor's call of another (<see cref="ConstructorAt"/>); null where it is neither.</summary>
        private static SyntaxNode? MakingSite(SyntaxNode site) => site switch
        {
            ImplicitObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax => site,
            TypeSyntax { Parent: ObjectCreationExpressionSyntax created } when created.Type == site => created,
            _ => null,
        };

        /// <summary>The constructor the code at <paramref name="site"/> makes a value by (<see cref="MakingSite"/>); null where it makes none, or the compiler binds none.</summary>
        private IMethodSymbol? MakingAt(SyntaxNode site)
            => MakingSite(site) is { } making && _model.GetSymbolInfo(making).Symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor ? constructor : null;

        /// <summary>
        /// The kind of a reference of <paramref name="kind"/> to <paramref name="symbols"/>: a call of members the compiler makes
        /// that are their type's (<see cref="IsItsTypes"/>) names the type that makes them - a reference of it, never a making
        /// of one, which a call of a type is; any other as it is.
        /// </summary>
        private string KindOf(string kind, IReadOnlyCollection<ISymbol> symbols)
            => kind == CodeEdgeKinds.Calls && symbols.Count > 0 && symbols.All(symbol => Declaration(symbol) is { } at && IsItsTypes(at)) ? CodeEdgeKinds.References : kind;

        /// <summary>
        /// Where <paramref name="symbol"/> is a member of a type of the repository's whose initialization runs code - its static
        /// constructor - a reference from <paramref name="from"/> to that type, once: its first
        /// use runs it (<see cref="FirstRuns"/>); of a type only generated code declares, to its static constructor, whose id
        /// what that runs is said from (<see cref="FirstRuns"/>).
        /// </summary>
        private void Initializes(QualifiedName from, ISymbol symbol, int line, SyntaxNode site)
        {
            var used = FirstUsed(symbol).ToList();

            if (used.Count == 0 || Declaration(symbol)?.ContainingType is not { } holder)
            {
                return;
            }

            var targets = used.SelectMany(OwnTargetsOf).Where(target => target != from.Whole() && _reached.Add((from.Whole(), target))).ToList();

            if (targets.Count > 0)
            {
                _madeAt[_references.Count] = site;
                // It runs what the type's first use does, and makes no value of it.
                _references.Add(new ExtractReference(from, CodeEdgeKinds.Uses, holder.Name, line) { Targets = targets, MakesNone = targets.All(target => !CodeGraphGeneratedMember.Is(target)) });
            }
        }

        /// <summary>
        /// Says what runs each static constructor the file writes: each static member it stores to, of whatever type, whose value
        /// it gives, by an edge from that member - one it writes, one whose item or member it writes, or one a call it makes for
        /// no value is made on (<c>Map.Add(1, 2);</c>), each write as the one owner of what is a write reads it
        /// (<see cref="CSharpWrites.Of"/>) - or, where it stores to none, its type, whose first use runs it. So a change of what
        /// it runs reaches what reads what it gives, never each first use of its type. Of a type only generated code declares,
        /// each of whose uses names the constructor's own id (<see cref="FirstUsed"/>), what one that stores runs is said from an
        /// id of its own (<see cref="CodeGraphGeneratedMember.Initialization"/>), which those members alone lead to.
        /// </summary>
        private void FirstRuns()
        {
            foreach (var syntax in read.Sites.Declarations.Keys.OfType<ConstructorDeclarationSyntax>().Where(syntax => syntax.Modifiers.Any(Microsoft.CodeAnalysis.CSharp.SyntaxKind.StaticKeyword)))
            {
                if (_model.GetDeclaredSymbol(syntax) is not { } constructor)
                {
                    continue;
                }

                var stored = new HashSet<string>(StringComparer.Ordinal);

                foreach (var node in Work.Each(syntax.DescendantNodes()))
                {
                    var into = CSharpWrites.Of(node, _model).Select(write => write.Target);

                    // A call made for what it does, and for no value, may change what it is made on.
                    if (node is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax or ConditionalAccessExpressionSyntax } made)
                    {
                        into = into.Append(made.Expression);
                    }

                    stored.UnionWith(into.SelectMany(StaticsIn).SelectMany(OwnTargetsOf));
                }

                IEnumerable<string> runs = OwnTargetsOf(constructor);

                if (Unwritten(constructor.ContainingType))
                {
                    if (stored.Count == 0)
                    {
                        continue;
                    }

                    var given = CodeGraphGeneratedMember.Initialization(IdOf(constructor));
                    read.Owner.Declares(given, open: false);
                    _given[constructor] = given;
                    runs = [given];
                }

                foreach (var to in runs)
                {
                    foreach (var from in stored.Count > 0 ? stored : OwnTargetsOf(constructor.ContainingType))
                    {
                        Work.Step();
                        _edges.Add(new ExtractEdge(from, to, CodeEdgeKinds.Calls, LineOf(syntax)));
                    }
                }
            }
        }

        /// <summary>What is said from each static constructor of a type only generated code declares that stores to a static member, by the id it is said from (<see cref="FirstRuns"/>).</summary>
        private readonly Dictionary<ISymbol, string> _given = new(SymbolEqualityComparer.Default);

        /// <summary>Each static field, property and event <paramref name="target"/>, what a write or a call is made on, goes through, itself among them.</summary>
        private IEnumerable<ISymbol> StaticsIn(ExpressionSyntax target)
        {
            for (ExpressionSyntax? at = target; at is not null;)
            {
                Work.Step();

                if (at is SimpleNameSyntax or MemberAccessExpressionSyntax && _model.GetSymbolInfo(at).Symbol is { IsStatic: true } named and (IFieldSymbol or IPropertySymbol or IEventSymbol))
                {
                    yield return named;
                }

                at = at switch
                {
                    ParenthesizedExpressionSyntax inner => inner.Expression,
                    MemberAccessExpressionSyntax access => access.Expression,
                    ElementAccessExpressionSyntax item => item.Expression,
                    InvocationExpressionSyntax call => call.Expression,
                    ConditionalAccessExpressionSyntax asked => asked.Expression,
                    PostfixUnaryExpressionSyntax kept => kept.Operand,
                    _ => null,
                };
            }
        }

        /// <summary>What the first use of <paramref name="type"/> runs of its declaration (<see cref="FirstUse"/>), told once a type a compilation.</summary>
        private IReadOnlyList<ISymbol> FirstUseOf(INamedTypeSymbol type)
        {
            return once.FirstUses(type, first => [.. FirstUse(first)]);
        }

        /// <summary>
        /// What a use of <paramref name="symbol"/> runs first, where it is a member of a type of the repository's whose
        /// initialization runs code: the type, of a written one, whose node leads to a static constructor that stores to nothing
        /// (<see cref="FirstRuns"/>); of one only generated code declares its static constructor, never all its members reach. None of any other.
        /// </summary>
        private IEnumerable<ISymbol> FirstUsed(ISymbol symbol)
            => Declaration(symbol)?.ContainingType is { } holder && !Outside(holder) && FirstUseOf(holder) is { Count: > 0 } runs
                ? Unwritten(holder) ? holder.StaticConstructors : [holder]
                : [];

        /// <summary>
        /// What the compiler says the code at <paramref name="site"/> names, as <paramref name="reference"/> asks of it, and how it
        /// binds the name there (<paramref name="told"/>) - none where what it names is read off a declaration, not a binding: the
        /// member an override overrides, a record's parameter's property.
        /// </summary>
        private IEnumerable<ISymbol> SymbolsAt(SyntaxNode site, ExtractReference reference, out SymbolInfo? told)
        {
            told = null;

            switch (site)
            {
                case MemberDeclarationSyntax member when reference.Kind == CodeEdgeKinds.Overrides:
                    return _model.GetDeclaredSymbol(member) switch
                    {
                        IMethodSymbol { OverriddenMethod: { } overridden } => [overridden],
                        IPropertySymbol { OverriddenProperty: { } overridden } => [overridden],
                        IEventSymbol { OverriddenEvent: { } overridden } => [overridden],
                        _ => [],
                    };

                case ParameterSyntax parameter:
                    return _model.GetDeclaredSymbol(parameter) is { ContainingSymbol.ContainingType: { } record } given
                        ? record.IsRecord ? ValueOf(record, given.Name) : record.GetMembers(given.Name).OfType<IPropertySymbol>()
                        : [];

                case AttributeSyntax attribute:
                {
                    var info = _model.GetSymbolInfo(attribute);
                    told = info;
                    return info.Symbol is IMethodSymbol { ContainingType: { } attributeType } ? [attributeType] : Candidates(info);
                }

                case ImplicitObjectCreationExpressionSyntax created:
                {
                    var info = _model.GetSymbolInfo(created);
                    told = info;
                    return info.Symbol is IMethodSymbol { ContainingType: { } made } ? [made] : [];
                }
            }

            var named = Named(_model, site);

            if (Given(site, named) is { } method)
            {
                return [method];
            }

            told = named;
            return Meant(named);
        }

        /// <summary>
        /// The method the code at <paramref name="site"/> gives as a value where a <see cref="Delegate"/> of no one type is wanted, so by its own type - <c>app.MapGet("/", Costs.Of)</c> -: the compiler binds
        /// it, and says of the name (<paramref name="named"/>) alone that it chose none of its group, though nothing is in error; its operation says which it is. Null of any other name.
        /// </summary>
        private IMethodSymbol? Given(SyntaxNode site, SymbolInfo named)
            => named is { Symbol: null, CandidateReason: CandidateReason.OverloadResolutionFailure }
                && Qualified(site) is var whole
                && _model.GetOperation(whole) is Microsoft.CodeAnalysis.Operations.IMethodReferenceOperation { Method: var method }
                && _errors.First(whole.Span) is null ? method : null;

        /// <summary>
        /// What a name the compiler binds as <paramref name="info"/> says means, the one rule of it: the symbol it binds to; else
        /// each member of the method group it names (<see cref="Candidates"/>); none for a name in error - ambiguous, out of
        /// reach - which is a doubt of its own, never a guess among the candidates.
        /// </summary>
        private static IEnumerable<ISymbol> Meant(SymbolInfo info) => info.Symbol is { } symbol ? [symbol] : Candidates(info);

        /// <summary>A method group's members, each of which the code may mean where it names the group as a value; none for a name in error.</summary>
        private static IEnumerable<ISymbol> Candidates(SymbolInfo info)
            => info.CandidateReason is CandidateReason.MemberGroup ? info.CandidateSymbols : [];

        /// <summary>
        /// What each body of the file runs that no reference of it names - its operations' methods, constructors, operators,
        /// conversions, members and the methods C# calls by a pattern - as references of their own, each where it reaches a
        /// declaration of the repository no reference of its node already reaches; each <c>dynamic</c> operation a doubt.
        /// </summary>
        private void Bodies()
        {
            var root = read.Sites.Model.SyntaxTree.GetCompilationUnitRoot();

            foreach (var syntax in root.DescendantNodesAndSelf(Descends))
            {
                Work.Step();

                if (!IsBody(syntax))
                {
                    continue;
                }

                if (_model.GetOperation(syntax) is not { } body)
                {
                    if (owning && syntax is BaseMethodDeclarationSyntax { Body: not null } or BaseMethodDeclarationSyntax { ExpressionBody: not null } or AccessorDeclarationSyntax { Body: not null } or AccessorDeclarationSyntax { ExpressionBody: not null })
                    {
                        _codeless.Add((syntax, $"its compiler gives none of the code of its {syntax.Kind()} at line {LineOf(syntax)}, so what that code runs is not told"));
                    }

                    continue;
                }

                _body = body;
                _disposals = null;
                _initializer = syntax is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax or PropertyDeclarationSyntax } ? FromOf(syntax) : null;

                TextSpan? spelt = null;

                foreach (var operation in body.DescendantsAndSelf())
                {
                    Work.Step();

                    // What stands in a nameof is a text its compiler makes, and none of it runs.
                    if (operation is INameOfOperation)
                    {
                        spelt = operation.Syntax.Span;
                    }

                    if (spelt?.Contains(operation.Syntax.Span) == true)
                    {
                        continue;
                    }

                    Ran(operation);
                }
            }

            static bool Descends(SyntaxNode node) => node is not (BlockSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or AttributeSyntax or GlobalStatementSyntax or ConstructorInitializerSyntax);
        }

        /// <summary>Whether <paramref name="syntax"/> is one whose operations are a body of the file's: a member's, an initializer's, an attribute's, the file's top's.</summary>
        private static bool IsBody(SyntaxNode syntax) => syntax switch
        {
            BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or AttributeSyntax => true,
            ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax or IndexerDeclarationSyntax } => true,
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } or PropertyDeclarationSyntax or ParameterSyntax or EnumMemberDeclarationSyntax } => true,
            TypeDeclarationSyntax { ParameterList: not null } => true,
            CompilationUnitSyntax unit => unit.Members.Any(member => member is GlobalStatementSyntax),
            _ => false,
        };

        /// <summary>What <paramref name="operation"/> runs or names, as a reference of the node whose code it is.</summary>
        private void Ran(IOperation operation)
        {
            switch (operation)
            {
                // A constructor's call of its base's its code writes no word of, which its compiler puts in its body.
                case IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Constructor } chained, Syntax: not (ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax) } invocation:
                    Implies(operation, chained, chains: true);
                    Reaches(operation, CodeEdgeKinds.Calls, CopiedBy(chained));
                    Finds(invocation, chained, invocation.Instance, invocation.Arguments);
                    break;

                case IInvocationOperation invocation:
                    Reaches(operation, CodeEdgeKinds.Calls, invocation.TargetMethod, CopiedBy(invocation.TargetMethod));
                    Compares(invocation);
                    Writes(invocation);
                    Raised(invocation);
                    Handed(invocation, invocation.TargetMethod, invocation.TargetMethod, invocation.Arguments);
                    Finds(invocation, invocation.TargetMethod, invocation.Instance, invocation.Arguments);
                    break;

                case IConstructorBodyOperation constructor:
                    Chained(constructor);
                    break;

                case IObjectCreationOperation { Constructor: { } constructor } created:
                    // A new's own reference says what it is given, and an attribute's; a making no word of the code writes - of an
                    // interpolated string's handler - has none, and may give its constructor anything.
                    if (created.Syntax is BaseObjectCreationExpressionSyntax or AttributeSyntax)
                    {
                        Implies(operation, constructor, chains: false);
                    }
                    else
                    {
                        Reaches(operation, CodeEdgeKinds.Calls, constructor);
                    }

                    Reaches(operation, CodeEdgeKinds.Calls, CopiedBy(constructor));
                    Handed(created, constructor, constructor.ContainingType, created.Arguments);
                    Finds(created, constructor, null, created.Arguments);
                    break;

                case IPropertyReferenceOperation property:
                    Reaches(operation, CodeEdgeKinds.Uses, property.Property);
                    Finds(property, property.Property, property.Instance, property.Arguments);
                    break;

                case IFieldReferenceOperation field:
                    Reaches(operation, CodeEdgeKinds.Uses, field.Field);
                    break;

                case IEventReferenceOperation @event:
                    Reaches(operation, CodeEdgeKinds.Uses, @event.Event);
                    break;

                case IMethodReferenceOperation method:
                    Reaches(operation, CodeEdgeKinds.Calls, method.Method);
                    break;

                // A && or || of a type's own & or | asks first the false or the true the type declares beside it.
                case IBinaryOperation { OperatorMethod: { } called, OperatorKind: var asks }:
                    Reaches(operation, CodeEdgeKinds.Calls, called, asks switch
                    {
                        BinaryOperatorKind.ConditionalAnd => AskedBeside(called, WellKnownMemberNames.FalseOperatorName),
                        BinaryOperatorKind.ConditionalOr => AskedBeside(called, WellKnownMemberNames.TrueOperatorName),
                        _ => null,
                    });
                    break;

                // A text and a value put together, and a value a text is written of.
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String } put:
                    Prints(operation, Taken(put.LeftOperand), formatted: false);
                    Prints(operation, Taken(put.RightOperand), formatted: false);
                    break;

                case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String } put:
                    Prints(operation, Taken(put.Value), formatted: false);
                    break;

                case IInterpolationOperation written:
                    Prints(operation, Taken(written.Expression), formatted: true);
                    break;

                // The type that takes an interpolated string's parts is code of its own, but a library's prints them.
                case IInterpolatedStringAppendOperation { AppendCall: IInvocationOperation { TargetMethod: var appends, Arguments: [var given, ..] } } when Outside(appends):
                    Prints(operation, Taken(given.Value), formatted: true);
                    break;

                case ITupleBinaryOperation compared:
                    Reaches(operation, CodeEdgeKinds.Calls, [.. Compares(compared)]);
                    break;

                case IListPatternOperation list:
                    Reads(operation, list.LengthSymbol, list.IndexerSymbol);
                    break;

                case ISlicePatternOperation slice:
                    Reads(operation, slice.SliceSymbol);
                    break;

                // x[^1] and x[1..] of a type that declares no indexer of an index or a range.
                case IImplicitIndexerReferenceOperation index:
                    Reads(operation, index.LengthSymbol, index.IndexerSymbol);
                    break;

                case IUnaryOperation { OperatorMethod: { } called }:
                    Reaches(operation, CodeEdgeKinds.Calls, called);
                    break;

                case ICompoundAssignmentOperation { OperatorMethod: { } called }:
                    Reaches(operation, CodeEdgeKinds.Calls, called);
                    break;

                case IIncrementOrDecrementOperation { OperatorMethod: { } called }:
                    Reaches(operation, CodeEdgeKinds.Calls, called);
                    break;

                case IConversionOperation { OperatorMethod: { } called }:
                    Reaches(operation, CodeEdgeKinds.Calls, called);
                    break;

                case IRecursivePatternOperation { DeconstructSymbol: { } deconstruct }:
                    Reaches(operation, CodeEdgeKinds.Calls, deconstruct);
                    break;

                // A positional pattern, or a "var (one, two)", whose Deconstruct the compiler does not bind.
                case IRecursivePatternOperation { DeconstructSymbol: null, Syntax: (RecursivePatternSyntax { PositionalPatternClause: not null } or ParenthesizedVariableDesignationSyntax) and var pattern } positional:
                    NoDeconstruct(pattern, positional.MatchedType);
                    break;

                case IDeconstructionAssignmentOperation { Syntax: AssignmentExpressionSyntax assignment } deconstruction:
                    Deconstructions(operation, _model.GetDeconstructionInfo(assignment), assignment.Left, deconstruction.Value.Type);
                    break;

                case IForEachLoopOperation { Syntax: CommonForEachStatementSyntax loop }:
                    var each = _model.GetForEachStatementInfo(loop);
                    Reaches(operation, CodeEdgeKinds.Calls, each.GetEnumeratorMethod, each.MoveNextMethod, each.CurrentProperty, each.DisposeMethod);

                    if (loop is ForEachVariableStatementSyntax taken)
                    {
                        Deconstructions(operation, _model.GetDeconstructionInfo(taken), taken.Variable, each.ElementType);
                    }

                    break;

                // No operation nor question of the compiler's says what a fixed statement pins a value by: it is asked to bind the call it is.
                case { Kind: OperationKind.None, Syntax: FixedStatementSyntax pinned }:
                    foreach (var value in pinned.Declaration.Variables.Select(variable => variable.Initializer?.Value).OfType<ExpressionSyntax>().Where(value => !value.IsKind(SyntaxKind.AddressOfExpression)))
                    {
                        Work.Step();

                        if (_model.GetTypeInfo(value).Type is { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.TypeParameter } type
                            && _model.GetSpeculativeSymbolInfo(value.SpanStart, SyntaxFactory.ParseExpression($"default({type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}).GetPinnableReference()"), SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol pins)
                        {
                            Reaches(operation, CodeEdgeKinds.Calls, pins.ReducedFrom ?? pins);
                        }
                    }

                    break;

                case IAwaitOperation { Syntax: AwaitExpressionSyntax awaited }:
                    var info = _model.GetAwaitExpressionInfo(awaited);
                    Reaches(operation, CodeEdgeKinds.Calls, info.GetAwaiterMethod, info.IsCompletedProperty, info.GetResultMethod);
                    break;

                case IUsingOperation { Resources: IVariableDeclarationGroupOperation group }:
                    Disposes(operation, group);
                    break;

                case IUsingOperation { Resources: var resource }:
                    Disposes(operation, resource.Syntax, resource.Type);
                    break;

                case IUsingDeclarationOperation { DeclarationGroup: var declared }:
                    Disposes(operation, declared);
                    break;

                // The making its reader says (CSharpReadSites.CopyOf), a call of the copy constructor and of the one code writes that it runs.
                case IWithOperation { CloneMethod: { } clone }:
                {
                    var (made, written) = CopiesOf(clone.ContainingType);

                    foreach (var ran in new[] { made ?? clone, written }.OfType<IMethodSymbol>())
                    {
                        Implies(operation, ran, chains: false);
                    }

                    break;
                }

                case ICollectionExpressionOperation collection:
                    Reaches(operation, CodeEdgeKinds.Calls, collection.ConstructMethod);
                    Adds(collection);
                    break;

                case ITypeOfOperation { TypeOperand: var type }:
                    Reaches(operation, CodeEdgeKinds.References, type);
                    break;

                case IDynamicInvocationOperation or IDynamicMemberReferenceOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
                    Doubt(operation.Syntax, "a call on a value that is dynamic, which the compiler binds while the code runs", CSharpExtractor.DynamicCall);
                    break;
            }
        }

        /// <summary>Of a type's own <c>&amp;</c> or <c>|</c>, <paramref name="called"/>, the operator <paramref name="name"/> of its operand's type declared beside it; null where none is.</summary>
        private static IMethodSymbol? AskedBeside(IMethodSymbol called, string name)
            => called.ContainingType.GetMembers(name).OfType<IMethodSymbol>()
                .FirstOrDefault(asked => asked.Parameters is [{ Type: var given }] && SymbolEqualityComparer.Default.Equals(given, called.Parameters[0].Type));

        /// <summary>
        /// What <paramref name="compared"/>, an <c>==</c> or <c>!=</c> of two tuples, runs: the operator of each pair of their
        /// parts, at any depth, which the compiler binds as it does that operator between the two alone - asked of it so, for no
        /// operation of the tuples' says it -, and the <c>false</c> or <c>true</c> one that gives no bool is asked by.
        /// </summary>
        private IEnumerable<ISymbol> Compares(ITupleBinaryOperation compared)
        {
            var equal = compared.OperatorKind == BinaryOperatorKind.Equals;
            var open = new Stack<((IOperation? Written, ITypeSymbol? Type) Left, (IOperation? Written, ITypeSymbol? Type) Right)>([(Part(compared.LeftOperand), Part(compared.RightOperand))]);

            while (open.TryPop(out var pair))
            {
                Work.Step();

                if (Parts(pair.Left) is { } left && Parts(pair.Right) is { } right && left.Count == right.Count)
                {
                    for (var at = left.Count - 1; at >= 0; at--)
                    {
                        open.Push((left[at], right[at]));
                    }

                    continue;
                }

                if (_model.GetSpeculativeSymbolInfo(compared.Syntax.SpanStart, SyntaxFactory.ParseExpression($"{TextOf(pair.Left)} {(equal ? "==" : "!=")} {TextOf(pair.Right)}"), SpeculativeBindingOption.BindAsExpression).Symbol is not IMethodSymbol called)
                {
                    continue;
                }

                yield return called;

                if (called.ReturnType is { SpecialType: not SpecialType.System_Boolean } given
                    && given.GetMembers(equal ? WellKnownMemberNames.FalseOperatorName : WellKnownMemberNames.TrueOperatorName).FirstOrDefault() is { } asked)
                {
                    yield return asked;
                }
            }

            static (IOperation? Written, ITypeSymbol? Type) Part(IOperation operation)
            {
                while (operation is IConversionOperation { IsImplicit: true } or IParenthesizedOperation)
                {
                    Work.Step();
                    operation = operation is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)operation).Operand;
                }

                return (operation, operation.Type);
            }

            static List<(IOperation? Written, ITypeSymbol? Type)>? Parts((IOperation? Written, ITypeSymbol? Type) part)
                => part.Written is ITupleOperation written ? [.. written.Elements.Select(Part)]
                    : (part.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var one] } ? one : part.Type) is INamedTypeSymbol { IsTupleType: true, TupleElements: var items }
                        ? [.. items.Select(item => ((IOperation?)null, (ITypeSymbol?)item.Type))]
                        : null;

            static string TextOf((IOperation? Written, ITypeSymbol? Type) part)
                => part.Written is { } written ? $"({written.Syntax})" : $"default({part.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})";
        }

        /// <summary>What <paramref name="operation"/> reads a value by with no word that says so: each a property's use or a method's call.</summary>
        private void Reads(IOperation operation, params ISymbol?[] symbols)
        {
            foreach (var symbol in symbols.OfType<ISymbol>())
            {
                Reaches(operation, symbol is IMethodSymbol ? CodeEdgeKinds.Calls : CodeEdgeKinds.Uses, symbol);
            }
        }

        /// <summary>
        /// The <c>Add</c> each element of <paramref name="collection"/> is given its value by, where it is made as a collection
        /// initializer makes one: no operation says it, so the compiler is asked to bind the very call there, of a value of the
        /// type given that element - of a spread, one of its elements' type. Asked only of a type whose <c>Add</c> the repository
        /// may declare - on the nearest type it is built on that has one, or as an extension where none has - and none
        /// where a builder's method or an array makes it. A step for each element.
        /// </summary>
        private void Adds(ICollectionExpressionOperation collection)
        {
            if (collection.Elements.IsEmpty || collection.Type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type || collection.ConstructMethod is { MethodKind: not MethodKind.Constructor }
                || !type.AllInterfaces.Any(face => face.SpecialType == SpecialType.System_Collections_IEnumerable))
            {
                return;
            }

            var adding = type;

            while (adding is not null && adding.GetMembers(WellKnownMemberNames.CollectionInitializerAddMethodName).IsEmpty)
            {
                Work.Step();
                adding = adding.BaseType;
            }

            if (adding is not null && Outside(adding))
            {
                return;
            }

            var made = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            foreach (var element in collection.Elements)
            {
                Work.Step();

                var given = element is ISpreadOperation { ElementType: { } each } ? $"default({each.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})"
                    : element.Syntax is ExpressionElementSyntax written ? written.Expression.ToString()
                    : element.Syntax.ToString();

                if (_model.GetSpeculativeSymbolInfo(collection.Syntax.SpanStart, SyntaxFactory.ParseExpression($"default({made}).{WellKnownMemberNames.CollectionInitializerAddMethodName}({given})"), SpeculativeBindingOption.BindAsExpression).Symbol is IMethodSymbol add)
                {
                    Reaches(element.Syntax, CodeEdgeKinds.Calls, implied: null, add.ReducedFrom ?? add);
                }
            }
        }

        /// <summary>
        /// A raise of an event - its delegate invoked where its type holds it, at once or through <c>?.</c> - as a call of the
        /// event. Which handler it runs is not followed: each is reached from the member that writes it.
        /// </summary>
        private void Raised(IInvocationOperation invocation)
        {
            if (invocation.TargetMethod.MethodKind != MethodKind.DelegateInvoke)
            {
                return;
            }

            var held = invocation.Instance is IConditionalAccessInstanceOperation instance ? AccessOf(instance)?.Operation : invocation.Instance;

            if (held is IEventReferenceOperation { Event: var raised })
            {
                Reaches(invocation, CodeEdgeKinds.Calls, raised);
            }
        }

        /// <summary>
        /// Says the types of the repository's <paramref name="operation"/>, a call or a <c>new</c>, makes a value of with no word that
        /// says so where it stands (<see cref="CSharpMakers.MadeWith"/>) - what a container is given to register, what a
        /// deserializer fills, what a <c>new()</c> takes from the type it is given to, a type argument the compiler infers - or by a
        /// description (<see cref="Described"/>): of code outside the repository, which may run any of them, as a call of each
        /// constructor too, and of a structure, as one of its constructor of no parameter. One given to any other - a list's, a task's, a function's - is named and no more. Not a library's
        /// scanner (<see cref="CSharpLibraries.Scanners"/>), which takes a type argument for the assembly it scans.
        /// </summary>
        private void Handed(IOperation operation, IMethodSymbol member, ISymbol made, ImmutableArray<IArgumentOperation> values)
        {
            if (CSharpLibraries.ScannerOf(member) is not null)
            {
                return;
            }

            var outside = Outside(member.ContainingType);

            foreach (var type in _makers.MadeWith(made).Concat(Described(member, values).OfType<INamedTypeSymbol>()).Where(type => !Outside(type)).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
            {
                Work.Step();

                if (outside && !type.IsAbstract)
                {
                    Reaches(operation, CodeEdgeKinds.Calls, [.. type.InstanceConstructors]);
                }
                else if (type.TypeKind == TypeKind.Struct)
                {
                    Reaches(operation, CodeEdgeKinds.Calls, [.. type.InstanceConstructors.Where(constructor => constructor.Parameters.IsEmpty && !constructor.IsImplicitlyDeclared)]);
                }

                if (FromOf(operation.Syntax) is { } from)
                {
                    var targets = OwnTargetsOf(type).Where(target => target != from.Whole() && _makes.Add((from.Whole(), target))).ToList();

                    if (targets.Count > 0)
                    {
                        _madeAt[_references.Count] = operation.Syntax;
                        _references.Add(MadeOf(new ExtractReference(from, CodeEdgeKinds.References, type.Name, LineOf(operation.Syntax)) { Targets = targets }, type));
                    }
                }
            }
        }

        /// <summary>
        /// <paramref name="reference"/>, which names <paramref name="type"/> where a value of it is made by code that names no constructor: of a
        /// structure, a making of it by its constructor of no parameter, or by none where it writes none, for no other can be
        /// run so; of any other as it is, which any constructor of it may be run by.
        /// </summary>
        private ExtractReference MadeOf(ExtractReference reference, ITypeSymbol type)
            => type is INamedTypeSymbol { TypeKind: TypeKind.Struct } structure
                ? reference with { Kind = CodeEdgeKinds.Instantiates, Constructor = [.. structure.InstanceConstructors.Where(constructor => constructor.Parameters.IsEmpty).SelectMany(OwnTargetsOf).DefaultIfEmpty(reference.Targets![0]).Distinct(StringComparer.Ordinal)] }
                : reference;

        /// <summary>Each node and type whose value its code makes with no constructor said, so it is said once (<see cref="Handed"/>).</summary>
        private readonly HashSet<(string From, string Target)> _makes = [];

        /// <summary>
        /// What a constructor runs that no word of it says: where it chains to no constructor of its own type, each instance
        /// member's initializer of its type - an edge its compiler says, which no reference stands for, as one of its
        /// making by its head is (<see cref="Initializers"/>): the initializer writes its member, so nothing reads what the member
        /// holds there. The base's constructor it chains to where it names none is the call its compiler binds for it and puts
        /// in its body (<see cref="IConstructorBodyOperation.Initializer"/>), by overload resolution as a <c>base()</c> it wrote
        /// would be - reached as every call of its body is, never one picked here.
        /// </summary>
        private void Chained(IConstructorBodyOperation constructor)
        {
            // Of one only generated code declares, what it runs is said of its id (Constructs).
            if (_model.GetDeclaredSymbol(constructor.Syntax) is not IMethodSymbol made || FromOf(constructor.Syntax) is not { } from || (owning && Unwritten(made)))
            {
                return;
            }

            if (InitializationOf(made.ContainingType).Id is { } whole && !Hands(made))
            {
                if (_reached.Add((from.Whole(), whole)))
                {
                    _edges.Add(new ExtractEdge(from.Whole(), whole, CodeEdgeKinds.Calls, LineOf(constructor.Syntax)));
                }

                return;
            }

            foreach (var member in Before(made))
            {
                Work.Step();

                // No reference: what its own code reads or calls of the member, after, is told as one.
                foreach (var target in OwnTargetsOf(member).Where(target => target != from.Whole() && !_reached.Contains((from.Whole(), target))).Distinct(StringComparer.Ordinal))
                {
                    Work.Step();
                    _edges.Add(new ExtractEdge(from.Whole(), target, CodeEdgeKinds.Calls, LineOf(constructor.Syntax)) { Initializes = true });
                }
            }
        }

        /// <summary>
        /// For each type the file declares, by the part that says it: an edge from it to what making a value of it runs, where its own
        /// head makes it (<see cref="MadeByHead"/>), each instance member's initializer and the base's constructor no code says
        /// it chains to (<see cref="Chainable"/>). And, of a record built on another, the copy constructor it declares: a
        /// <c>with</c> of a value typed as its base runs it, and is bound to the base's, so what makes a value of it may. Of a
        /// type only generated code declares each of these is said from its constructors (<see cref="Makings"/>): whatever makes the
        /// type runs them.
        /// </summary>
        private void Initializers()
        {
            if (owning)
            {
                Constructed();
            }

            foreach (var (type, declared) in DeclaredTypes())
            {
                if (declared is not TypeDeclarationSyntax declaration)
                {
                    continue;
                }

                if (owning)
                {
                    Makings(type);
                    continue;
                }

                var making = MadeByHead(type) ? Making(type) : [];
                IEnumerable<ISymbol> copies = type.BaseType is { IsRecord: true } && CopiesOf(type).Own is { IsImplicitlyDeclared: false } copy ? [copy] : [];

                // What each of its constructors runs first, said once of the initialization they name (InitializationOf).
                if (InitializationOf(type) is { Id: { } whole, Members: var members })
                {
                    foreach (var member in members)
                    {
                        foreach (var to in OwnTargetsOf(member))
                        {
                            Work.Step();
                            _edges.Add(new ExtractEdge(whole, to, CodeEdgeKinds.Calls, LineOf(declaration)) { Initializes = true });
                        }
                    }
                }

                // What each member its compiler makes of a record reads; a Deconstruct its reader makes a node of says so itself.
                if (type.IsRecord)
                {
                    foreach (var made in Work.Each(type.GetMembers()).OfType<IMethodSymbol>().Where(made => IsOfARecord(made) && !MadeNodes(made, type).Any()))
                    {
                        foreach (var to in RecordReads(made).Distinct(StringComparer.Ordinal))
                        {
                            Work.Step();
                            _edges.Add(new ExtractEdge(IdOf(made), to, CodeEdgeKinds.Calls, LineOf(declaration)));
                        }
                    }
                }

                // And what the runtime compares a structure by that says nothing of it.
                foreach (var (from, to) in StructureReads(type))
                {
                    Work.Step();
                    _edges.Add(new ExtractEdge(from, to, CodeEdgeKinds.Calls, LineOf(declaration)));
                }

                foreach (var from in OwnTargetsOf(type))
                {
                    foreach (var (to, held) in making.Concat(copies).SelectMany(ran => OwnTargetsOf(ran).Select(to => (To: to, Held: IsHeld(ran)))).Where(ran => ran.To != from).DistinctBy(ran => ran.To, StringComparer.Ordinal))
                    {
                        Work.Step();
                        _edges.Add(new ExtractEdge(from, to, CodeEdgeKinds.Calls, LineOf(declaration)) { Initializes = held });
                    }
                }
            }
        }

        /// <summary>
        /// The constructors of its base a constructor of <paramref name="type"/> whose code no body holds (<see cref="MadeByHead"/>)
        /// may chain to with no code saying so - none where its primary constructor gives its base arguments, a call its compiler
        /// binds: each that may be called with no argument - every parameter optional or a params list - and that
        /// <paramref name="type"/> may reach. Its compiler binds one of them by overload resolution, but that call stands in no
        /// code a model of the file holds, so each it may be is reached: larger, never another than the one it binds.
        /// </summary>
        private IEnumerable<IMethodSymbol> Chainable(INamedTypeSymbol type)
            => type.BaseType is { } baseType && MadeByHead(type) && !Heads(type).Any(head => head.BaseList?.Types.Any(named => named is PrimaryConstructorBaseTypeSyntax) == true)
                ? baseType.InstanceConstructors.Where(constructor => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)
                    && _model.Compilation.IsSymbolAccessibleWithin(constructor, type))
                : [];

        /// <summary>
        /// Whether a value of <paramref name="type"/> is made by a constructor whose code no body holds, so what it runs is its
        /// type's: the one the compiler makes for a type that declares none - a record's copy constructor, which makes none but
        /// from another, is none that counts - or a primary constructor, which its head declares.
        /// </summary>
        private static bool MadeByHead(INamedTypeSymbol type)
            => type.InstanceConstructors.All(constructor => constructor.IsImplicitlyDeclared || IsCopy(constructor)) || Heads(type).Any(head => head.ParameterList is not null);

        /// <summary>Whether <paramref name="constructor"/> is a record's copy constructor, as C# tells one: it takes one value of the record, by value.</summary>
        private static bool IsCopy(IMethodSymbol constructor)
            => constructor is { MethodKind: MethodKind.Constructor, ContainingType: { IsRecord: true, IsReferenceType: true } record, Parameters: [{ RefKind: RefKind.None, Type: var given }] }
                && SymbolEqualityComparer.Default.Equals(given, record);

        /// <summary>The copy constructors of each record asked of, by its definition (<see cref="CopiesOf"/>).</summary>
        private readonly Dictionary<ISymbol, (IMethodSymbol? Own, IMethodSymbol? Written)> _copies = new(SymbolEqualityComparer.Default);

        /// <summary>
        /// The copy constructor of <paramref name="type"/>, and the first one code writes that it runs: itself, or - past each its
        /// compiler makes, which runs its base's and stands in no code - the nearest base's. Neither of a type that is no record.
        /// Each type of a chain is gone through once, however many of the chain are copied.
        /// </summary>
        private (IMethodSymbol? Own, IMethodSymbol? Written) CopiesOf(INamedTypeSymbol type)
        {
            var made = new List<(INamedTypeSymbol Type, IMethodSymbol? Own)>();
            IMethodSymbol? written = null;

            for (var at = type.OriginalDefinition; at is not null; at = at.BaseType?.OriginalDefinition)
            {
                Work.Step();

                if (_copies.TryGetValue(at, out var known))
                {
                    written = known.Written;
                    break;
                }

                var own = at.InstanceConstructors.FirstOrDefault(IsCopy);
                made.Add((at, own));

                if (own is not { IsImplicitlyDeclared: true })
                {
                    written = own;
                    break;
                }
            }

            foreach (var (one, own) in made)
            {
                _copies[one] = (own, written);
            }

            return _copies[type.OriginalDefinition];
        }

        /// <summary>The copy constructor code writes that <paramref name="called"/>, a record's its compiler makes, runs (<see cref="CopiesOf"/>); null of any other method, whose own code says what it runs.</summary>
        private IMethodSymbol? CopiedBy(IMethodSymbol called) => called.IsImplicitlyDeclared && IsCopy(called) ? CopiesOf(called.ContainingType).Written : null;

        /// <summary>The declaration of each part of <paramref name="type"/>.</summary>
        private static IEnumerable<TypeDeclarationSyntax> Heads(INamedTypeSymbol type)
            => type.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).OfType<TypeDeclarationSyntax>();

        /// <summary>Each field and property of a value of <paramref name="type"/> that its declaration gives an initializer.</summary>
        private static IEnumerable<ISymbol> Initialized(INamedTypeSymbol type)
            => type.GetMembers().Where(member => !member.IsStatic && member is IFieldSymbol { IsConst: false, IsImplicitlyDeclared: false } or IPropertySymbol
                && member.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null } or PropertyDeclarationSyntax { Initializer: not null }));

        /// <summary>
        /// What taking apart a value of <paramref name="type"/> at <paramref name="site"/> is where the compiler binds no
        /// <c>Deconstruct</c> of it - the one rule of a deconstruction's and a positional pattern's: nothing of a tuple, which
        /// C# takes apart by itself; of any other value, or one whose type the compiler cannot tell, a doubt with its error.
        /// </summary>
        private void NoDeconstruct(SyntaxNode site, ITypeSymbol? type)
        {
            if (type is not INamedTypeSymbol { IsTupleType: true })
            {
                CannotBind(site, "Deconstruct");
            }
        }

        /// <summary>
        /// Each <c>Deconstruct</c> a deconstruction calls, of the whole - <paramref name="left"/>, taking apart a value of
        /// <paramref name="type"/> - and of each part taken apart in turn, as the compiler binds it (<see cref="DeconstructionInfo"/>):
        /// the one owner of a deconstruction's calls in a file it binds. None of a tuple, which C# takes apart by itself; a part
        /// of no tuple whose <c>Deconstruct</c> the compiler cannot bind is a doubt with its error.
        /// </summary>
        private void Deconstructions(IOperation operation, DeconstructionInfo info, SyntaxNode left, ITypeSymbol? type)
        {
            var pending = new Stack<(DeconstructionInfo Info, SyntaxNode? Part, ITypeSymbol? Type)>();
            pending.Push((info, left, type));

            while (pending.TryPop(out var at))
            {
                Work.Step();

                // A part that names one variable takes nothing apart.
                if (PartsOf(at.Part) is not { } parts)
                {
                    continue;
                }

                if (at.Info.Method is { } method)
                {
                    Reaches(operation, CodeEdgeKinds.Calls, method);
                }
                else
                {
                    NoDeconstruct(operation.Syntax, at.Type);
                }

                for (var place = 0; place < at.Info.Nested.Length && place < parts.Count; place++)
                {
                    pending.Push((at.Info.Nested[place], parts[place], PartType(at.Info.Method, at.Type, place)));
                }
            }

            // The type of the part at place: what the Deconstruct called gives its out there - an extension's after what it is
            // called on - or the tuple's item there.
            static ITypeSymbol? PartType(IMethodSymbol? method, ITypeSymbol? whole, int place)
            {
                if (method is not null)
                {
                    var at = place + (method.IsExtensionMethod && method.MethodKind != MethodKind.ReducedExtension ? 1 : 0);
                    return at < method.Parameters.Length ? method.Parameters[at].Type : null;
                }

                return whole is INamedTypeSymbol { IsTupleType: true, TupleElements: var items } && place < items.Length ? items[place].Type : null;
            }
        }

        /// <summary>What a <c>using</c> disposes each variable <paramref name="group"/> declares by (<see cref="Disposes(IOperation, SyntaxNode, ITypeSymbol?)"/>).</summary>
        private void Disposes(IOperation operation, IVariableDeclarationGroupOperation group)
        {
            foreach (var declarator in group.Declarations.SelectMany(declaration => declaration.Declarators))
            {
                Work.Step();
                Disposes(operation, declarator.Syntax, declarator.Symbol.Type);
            }
        }

        /// <summary>
        /// What a <c>using</c> disposes the resource <paramref name="resource"/> writes - a variable's declarator, an
        /// expression - by, a value of <paramref name="type"/>: the call the compiler puts in the <c>finally</c> it lowers the
        /// <c>using</c> to (<see cref="Disposals"/>) - a method its pattern finds, a ref struct's <c>Dispose</c> or any type's
        /// <c>DisposeAsync</c> an <c>await using</c> finds, or else its contract's, <see cref="IDisposable.Dispose"/> or
        /// <see cref="IAsyncDisposable.DisposeAsync"/>, which runs what answers it for the type - never a method by its name.
        /// </summary>
        private void Disposes(IOperation operation, SyntaxNode resource, ITypeSymbol? type)
        {
            if (!Disposals().TryGetValue(resource, out var calls))
            {
                return;
            }

            foreach (var called in calls)
            {
                Work.Step();
                Reaches(operation, CodeEdgeKinds.Calls, called.ContainingType is { TypeKind: TypeKind.Interface } contract && type is not null
                    ? type.FindImplementationForInterfaceMember(called) ?? (SymbolEqualityComparer.Default.Equals(type, contract) ? called : null)
                    : called);
            }
        }

        /// <summary>
        /// The calls the compiler makes of no syntax of their own in the body <see cref="Bodies"/> reads, by the syntax each is
        /// made of - a <c>using</c>'s resource's, whose disposal is one - read once a body, when first asked, of the control
        /// flow graph the compiler lowers it to and of each graph of a lambda or a local function in it.
        /// </summary>
        private Dictionary<SyntaxNode, List<IMethodSymbol>> Disposals()
        {
            if (_disposals is not null)
            {
                return _disposals;
            }

            _disposals = [];
            var graphs = new Stack<ControlFlowGraph>([GraphOf(_body ?? throw new InvalidOperationException("a using is read in a body: the binder reads operations of bodies alone"))]);

            while (graphs.TryPop(out var graph))
            {
                foreach (var local in graph.LocalFunctions)
                {
                    Work.Step();
                    graphs.Push(graph.GetLocalFunctionControlFlowGraph(local));
                }

                foreach (var block in graph.Blocks)
                {
                    foreach (var operation in (block.BranchValue is { } branch ? block.Operations.Add(branch) : block.Operations).SelectMany(operation => operation.DescendantsAndSelf()))
                    {
                        Work.Step();

                        if (operation is IFlowAnonymousFunctionOperation function)
                        {
                            graphs.Push(graph.GetAnonymousFunctionControlFlowGraph(function));
                        }
                        else if (operation is IInvocationOperation { IsImplicit: true } call)
                        {
                            if (!_disposals.TryGetValue(call.Syntax, out var calls))
                            {
                                _disposals[call.Syntax] = calls = [];
                            }

                            calls.Add(call.TargetMethod);
                        }
                    }
                }
            }

            return _disposals;

            // The graph of a body, as the compiler makes one of each kind of body a using may stand in, in a lambda or not.
            static ControlFlowGraph GraphOf(IOperation body) => body switch
            {
                IMethodBodyOperation method => ControlFlowGraph.Create(method),
                IConstructorBodyOperation constructor => ControlFlowGraph.Create(constructor),
                IBlockOperation block => ControlFlowGraph.Create(block),
                IFieldInitializerOperation field => ControlFlowGraph.Create(field),
                IPropertyInitializerOperation property => ControlFlowGraph.Create(property),
                IParameterInitializerOperation parameter => ControlFlowGraph.Create(parameter),
                IAttributeOperation attribute => ControlFlowGraph.Create(attribute),
                _ => throw new InvalidOperationException($"a body of the kind '{body.Kind}' holds a using: the compiler makes a control flow graph of each body a statement may stand in"),
            };
        }

        /// <summary>The body <see cref="Bodies"/> reads the operations of now.</summary>
        private IOperation? _body;

        /// <summary>The field or property whose initializer <see cref="_body"/> is; null where it is another's.</summary>
        private QualifiedName? _initializer;

        /// <summary>What the code of each member's initializer binds (<see cref="ExtractNode.InitializedBy"/>), whatever else of the member reaches it.</summary>
        private readonly Dictionary<QualifiedName, SortedSet<string>> _initializes = [];

        /// <summary>The calls of no syntax of their own in <see cref="_body"/>, by the syntax each is made of (<see cref="Disposals"/>); null till asked.</summary>
        private Dictionary<SyntaxNode, List<IMethodSymbol>>? _disposals;

        /// <summary>
        /// A reference of the node whose code <paramref name="operation"/> is to each of <paramref name="symbols"/> that is a
        /// declaration of the repository no reference of that node already reaches.
        /// </summary>
        private void Reaches(IOperation operation, string kind, params ISymbol?[] symbols)
            => Reaches(operation.Syntax, kind, implied: null, symbols);

        /// <summary>
        /// A reference of the node whose code <paramref name="operation"/> is to the constructor <paramref name="ran"/> it runs with
        /// no word that says so (<see cref="ExtractReference.Implied"/>): its base's, which a constructor
        /// <paramref name="chains"/> to and gives no argument, said with it (<see cref="ExtractReference.Constructor"/>), or the one a
        /// making of the node runs, whose own reference says what it is given - which any other call of it the node makes, a
        /// container's registration of its type, is told apart from. What is no constructor - a record's clone - and a constructor
        /// its compiler makes, which names its type (<see cref="KindOf"/>), are reached as any member is.
        /// </summary>
        private void Implies(IOperation operation, IMethodSymbol ran, bool chains)
            => Reaches(operation.Syntax, CodeEdgeKinds.Calls, ran.MethodKind == MethodKind.Constructor && KindOf(CodeEdgeKinds.Calls, [ran]) == CodeEdgeKinds.Calls ? chains : null, ran);

        /// <summary>The references of <see cref="Reaches(IOperation, string, ISymbol?[])"/>; where <paramref name="implied"/> is given, runs of a constructor no word writes, chained to or made by (<see cref="Implies"/>).</summary>
        private void Reaches(SyntaxNode at, string kind, bool? implied, params ISymbol?[] symbols)
        {
            if (FromOf(at) is not { } from)
            {
                // Code in no declaration - an attribute of the assembly's - is the project's own, where the source is.
                foreach (var symbol in symbols.OfType<ISymbol>())
                {
                    Run(symbol);
                }

                return;
            }

            foreach (var symbol in symbols.OfType<ISymbol>())
            {
                Work.Step();

                if (from == _initializer)
                {
                    var binds = _initializes.TryGetValue(from, out var known) ? known : _initializes[from] = new SortedSet<string>(StringComparer.Ordinal);
                    binds.UnionWith(TargetsOf(symbol));
                }

                var targets = OwnTargetsOf(symbol).Where(target => implied is not { } chains ? _reached.Add((from.Whole(), target))
                    : (chains || !_reached.Contains((from.Whole(), target))) && _implied.Add((from.Whole(), target, chains))).ToList();

                if (targets.Count > 0)
                {
                    _madeAt[_references.Count] = at;
                    _references.Add(new ExtractReference(from, KindOf(kind, [symbol]), NameOf(symbol), LineOf(at))
                    {
                        Targets = targets,
                        Constructor = implied == true ? targets : null,
                        Implied = implied is not null,
                    });
                }

                Initializes(from, symbol, LineOf(at), at);
            }
        }

        /// <summary>
        /// Each edge from a member of an interface one of the file's types' own base list maps (<see cref="Mapped"/>) - one a
        /// base maps said where the base is declared, once, and an override of the base's answer reached by what it overrides -
        /// to the member of the repository that answers it for that type, where both are the repository's
        /// (<see cref="Answered"/>: <see cref="CodeEdgeKinds.Dispatches"/> to a written member, <see cref="CodeEdgeKinds.Calls"/>
        /// to the id of one only generated code declares); and from what an override only generated code declares overrides - a
        /// written member's node, or the id of one such code declares too - to that override's id, a
        /// <see cref="CodeEdgeKinds.Calls"/> edge, for no reference names it - a written override names what it overrides by its
        /// own <see cref="CodeEdgeKinds.Overrides"/> reference, an edge to it alone; and one the compiler makes of a record
        /// built on another, of its base's, so too. An interface's static abstract
        /// or virtual member too, which a call on a type parameter (<c>T.Create()</c>) runs as the type it is given answers it.
        /// </summary>
        private void Dispatches()
        {
            foreach (var (type, declared) in DeclaredTypes())
            {
                if (declared is not TypeDeclarationSyntax declaration)
                {
                    continue;
                }

                foreach (var member in type.GetMembers())
                {
                    Work.Step();

                    // An override only generated code declares is no node a reference names: what a call of what it overrides
                    // may come to is said here. A written one names what it overrides by its own reference.
                    if (!member.IsImplicitlyDeclared && OverriddenOf(member) is { } above && Generated(member))
                    {
                        Answered(above, member, declaration);
                    }

                    // One the compiler makes of a record is what a call of its base's comes to on a value of the record.
                    if (member is IMethodSymbol made && IsOfARecord(made) && OverriddenOf(made) is { } based && !Outside(based))
                    {
                        foreach (var from in RunAs(based))
                        {
                            Work.Step();
                            _edges.Add(new ExtractEdge(from, IdOf(made), CodeEdgeKinds.Calls, LineOf(declaration)));
                        }
                    }
                }

                // What the type's own base list maps, once (Mapped): an interface a base maps is the base's to say.
                foreach (var (member, answer) in Mapped(type, contract => !Outside(contract) || AcrossOf(contract) is not null))
                {
                    Answered(member, answer, declaration);
                }
            }
        }

        /// <summary>
        /// Each edge from what asks <paramref name="asked"/> - its node, or the id of a member only generated code declares,
        /// which every call of it names - to what answers or overrides it for a type,
        /// <paramref name="answer"/>: its node, a <c>dispatches</c> edge, as the linker joins one of a written member; of one
        /// only generated code declares its id, a <c>calls</c> edge, for its code
        /// runs wherever what it answers is called on a value of its type, which no node of a file says - what that code names
        /// said from the id by the own code of the project that declares it alone, so many types that map one answer, of any
        /// number of projects, say one edge each, never what it reaches again. Said at the type's declaration; each end the
        /// repository's own (<see cref="OwnTargetsOf"/>).
        /// </summary>
        private void Answered(ISymbol asked, ISymbol answer, SyntaxNode declaration)
        {
            var kind = Declaration(answer) is { } answering && Unwritten(answering) ? CodeEdgeKinds.Calls : CodeEdgeKinds.Dispatches;
            var tos = OwnTargetsOf(answer).Distinct(StringComparer.Ordinal).ToList();

            // What answers code outside the repository is asked by nothing of the repository's: no edge of it is said.
            foreach (var from in OwnTargetsOf(asked))
            {
                foreach (var to in tos.Where(to => to != from))
                {
                    Work.Step();
                    _edges.Add(new ExtractEdge(from, to, kind, LineOf(declaration)));
                }
            }
        }

        /// <summary>
        /// Each type the file declares, with its declaration, by the part that says it (<see cref="SaidBy"/>): a type of parts
        /// is said once, wherever the others are. The one walk of the file's types.
        /// </summary>
        private IEnumerable<(INamedTypeSymbol Type, BaseTypeDeclarationSyntax Declaration)> DeclaredTypes()
        {
            foreach (var syntax in read.Sites.Declarations.Keys)
            {
                Work.Step();

                if (syntax is BaseTypeDeclarationSyntax declaration && _model.GetDeclaredSymbol(declaration) is INamedTypeSymbol type
                    && (SaidBy(type) is not { } first || (first.SyntaxTree == declaration.SyntaxTree && first.Span.Start == declaration.SpanStart)))
                {
                    yield return (type, declaration);
                }
            }
        }

        /// <summary>
        /// The part that says <paramref name="type"/>, told once: the first its compiler lists that a file of the repository's
        /// writes, so what the type's parts say together stands in a file the graph links wherever it has one; of a type none
        /// writes, the first. Null of a type no part declares.
        /// </summary>
        private SyntaxReference? SaidBy(INamedTypeSymbol type)
        {
            return once.Says(type, one => Work.Each(one.DeclaringSyntaxReferences).FirstOrDefault(part => TreePath(part.SyntaxTree) is not null) ?? one.DeclaringSyntaxReferences.FirstOrDefault());
        }

        /// <summary>
        /// Of each class the file declares at the edge of its compilation, by the part that says it (<see cref="CSharpDataSources.Across"/>):
        /// an edge from each test of another project's it runs to what each data source of that test finds when it does, said
        /// at the class - a use, as the test's own data source is, whichever file declares either end.
        /// </summary>
        private void RunsAcross()
        {
            foreach (var (type, declared) in DeclaredTypes())
            {
                foreach (var (test, found) in sources.Across(_model.Compilation, type))
                {
                    var tos = found.SelectMany(OwnTargetsOf).Distinct(StringComparer.Ordinal).ToList();

                    foreach (var run in found)
                    {
                        if (Declaration(run) is { } at && Unwritten(at))
                        {
                            Run(run);
                        }
                    }

                    foreach (var from in OwnTargetsOf(test))
                    {
                        foreach (var to in tos)
                        {
                            Work.Step();
                            _edges.Add(new ExtractEdge(from, to, CodeEdgeKinds.Uses, LineOf(declared)));
                        }
                    }
                }
            }
        }

        /// <summary>The member whose code the local function <paramref name="local"/> stands in, at any depth of functions; null where it stands in none.</summary>
        private static ISymbol? Holding(IMethodSymbol local)
        {
            ISymbol? at = local;

            while (at is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
            {
                Work.Step();
                at = at.ContainingSymbol;
            }

            return at is null ? null : Declaration(at);
        }

        /// <summary>The ids of what <paramref name="symbol"/> is that are the repository's own (<see cref="TargetsOf"/>): none of code outside it.</summary>
        private IEnumerable<string> OwnTargetsOf(ISymbol symbol) => TargetsOf(symbol).Where(target => !CodeGraphOutside.Is(target));

        /// <summary>
        /// The ids of what <paramref name="symbol"/> is: each node of the repository that declares it, once, however many parts
        /// of it there are (<see cref="DeclaredBy"/>); of a member the compiler makes - whatever syntax the compiler says declares it, which is its type's - the node
        /// made of it, else its type's; of one only code no file the graph links declares - what a generator or a build wrote,
        /// or a file the graph keeps out -, a member its compiler makes of a type declared so among them, its one id
        /// (<see cref="IdOf"/>), which what its code names is said from by its own project's code alone;
        /// its outside id where no source the compilation reads declares it; none where it is no declaration the graph holds or counts - a local, a parameter, a
        /// namespace, a type parameter. Of one a project another compiler compiles declares, the nodes its share says declare it
        /// alone (<see cref="NodesAcross"/>): what only a generator or a build wrote there is given neither an id of such code nor an
        /// outside id, so it is none (<see cref="UnplacedIn"/>).
        /// </summary>
        private IEnumerable<string> TargetsOf(ISymbol symbol)
        {
            var at = Declaration(symbol);

            if (at is null)
            {
                yield break;
            }

            var found = false;

            foreach (var id in DeclaredBy(at))
            {
                Work.Step();
                found = true;
                yield return id;
            }

            if (found)
            {
                yield break;
            }

            // What a project another compiler compiles declares is the node its share says declares it.
            if (AcrossOf(at) is { } across)
            {
                foreach (var id in NodesAcross(at, across).Nodes)
                {
                    yield return id;
                }

                yield break;
            }

            // A local function of such code is the member it stands in, whose code its own is (OwnerOf): its compiler gives it no id of
            // its own. In a member written code declares a part of, it is none: that member's code is the project's.
            if (at is IMethodSymbol { MethodKind: MethodKind.LocalFunction } local && Unwritten(at))
            {
                if (Holding(local) is { } holding && Unwritten(holding))
                {
                    yield return IdOf(holding);
                }

                yield break;
            }

            // What only a generator or a build wrote declares is its id, whoever names it: one edge to it, never what it reaches.
            if (Unwritten(at))
            {
                yield return IdOf(at);
                yield break;
            }

            // A member the compiler makes is the node made of it where its reader makes one - a positional record's Deconstruct,
            // declared by the record's parameter list - and else the declaration that makes it, its type's: a constructor, which
            // makes it, and what it makes of what the type declares - a record's Equals, its operators, a delegate's Invoke - so a
            // change of the type reaches what runs it, and one of a value a record's reads.
            if (at.IsImplicitlyDeclared && at.ContainingType is { } holder && !Outside(holder))
            {
                foreach (var id in MadeNodes(at, holder))
                {
                    found = true;
                    yield return id;
                }

                if (!found)
                {
                    foreach (var type in TargetsOf(holder))
                    {
                        found = true;
                        yield return type;
                    }

                    // With it, of a record's, the member itself, whose id leads to each value it reads (RecordReads).
                    if (found && at is IMethodSymbol made && IsOfARecord(made))
                    {
                        yield return IdOf(made);
                    }
                }
            }

            // Code no source the compilation reads declares is outside the repository; one a file of the repository declares
            // that holds no node of it is none of that (Unplaced). C#'s outside id: the assembly as its container, the
            // documentation id as its symbol (M:System.String.Join(System.String,System.String[])), read by the one reader of an
            // outside declaration's id (CSharpLibraries.IdOf).
            if (!found && CSharpLibraries.IdOf(at) is { Length: > 0 } documented && at.ContainingAssembly is { Name: { Length: > 0 } assembly })
            {
                yield return CodeGraphOutside.Of(assembly, documented);
            }
        }

        /// <summary>
        /// What <paramref name="made"/>, a member the compiler makes of a record, runs and reads, as C# says of each: <c>ToString</c>
        /// runs <c>PrintMembers</c>, which reads each public field and property the record declares, runs the <c>ToString</c> of
        /// what each holds, and runs its base's; an operator, and an <c>Equals</c> of another type, runs the record's own
        /// <c>Equals</c>, which reads each field - an automatic property's, that property - compares what each holds as
        /// <see cref="EqualityComparer{T}.Default"/> does (<see cref="CSharpBases.EqualsOf"/>), and runs its base's, as
        /// <c>GetHashCode</c> does, each of them the <c>EqualityContract</c> of a record that is a class, where the record writes its own;
        /// <c>Deconstruct</c> reads the property of each parameter, a base's where the record makes none (<see cref="ValueOf"/>). None of any
        /// other member. The one owner of it. Each is the ids it runs by (<see cref="RunAs"/>, <see cref="RunOn"/>).
        /// </summary>
        private IEnumerable<string> RecordReads(IMethodSymbol made)
        {
            if (!IsOfARecord(made))
            {
                return [];
            }

            var type = made.ContainingType;
            var on = type.BaseType is { IsRecord: true } based ? based : null;

            return made.Name switch
            {
                WellKnownMemberNames.ObjectToString => Named(type, Printing).SelectMany(RunAs),
                Printing => type.GetMembers().Where(IsPrinted).SelectMany(value => With(value, WellKnownMemberNames.ObjectToString, comparer: false)).Concat(Named(on, Printing).SelectMany(RunAs)),
                WellKnownMemberNames.InequalityOperatorName or WellKnownMemberNames.EqualityOperatorName => OwnEquals(type).SelectMany(RunAs),
                WellKnownMemberNames.ObjectEquals when !SymbolEqualityComparer.Default.Equals(made.Parameters[0].Type, type) => OwnEquals(type).SelectMany(RunAs),
                WellKnownMemberNames.ObjectEquals => Compared(type, made.Name, comparer: true).Concat(Contract().Concat(OwnEquals(on)).SelectMany(RunAs)),
                WellKnownMemberNames.ObjectGetHashCode => Compared(type, made.Name, comparer: true).Concat(Contract().Concat(Named(on, made.Name)).SelectMany(RunAs)),
                _ => made.Parameters.SelectMany(parameter => ValueOf(type, parameter.Name)).SelectMany(RunAs),
            };

            // The type a record that is a class says its values are compared as: one it writes is its code, and one its compiler makes is none.
            IEnumerable<ISymbol> Contract() => type.GetMembers("EqualityContract").Where(contract => contract is IPropertySymbol { IsImplicitlyDeclared: false });

            static IEnumerable<ISymbol> Named(INamedTypeSymbol? record, string name) => record?.GetMembers(name).OfType<IMethodSymbol>().Where(method => !method.IsStatic) ?? [];

            static IEnumerable<ISymbol> OwnEquals(INamedTypeSymbol? record)
                => Named(record, WellKnownMemberNames.ObjectEquals).Where(equals => equals is IMethodSymbol { Parameters: [{ Type: var given }] } && SymbolEqualityComparer.Default.Equals(given, record));

            static bool IsPrinted(ISymbol member)
                => member is { IsStatic: false, DeclaredAccessibility: Accessibility.Public }
                    and (IFieldSymbol { IsImplicitlyDeclared: false } or IPropertySymbol { IsIndexer: false, IsOverride: false, GetMethod: not null });
        }

        /// <summary>What <c>Equals</c> or <c>GetHashCode</c>, <paramref name="name"/>, made of <paramref name="type"/> reads and runs: each value one of the type holds (<see cref="CSharpBases.HeldBy"/>), and what is run on it, by a comparer or not (<see cref="RunOn"/>).</summary>
        private IEnumerable<string> Compared(INamedTypeSymbol type, string name, bool comparer) => CSharpBases.HeldBy(type).SelectMany(value => With(value, name, comparer));

        /// <summary>The ids of <paramref name="value"/>, a property or a field, and of what the member <paramref name="name"/> of what it holds runs.</summary>
        private IEnumerable<string> With(ISymbol value, string name, bool comparer)
            => RunAs(value).Concat(((value as IPropertySymbol)?.Type ?? (value as IFieldSymbol)?.Type) is { } held ? RunOn(held, name, comparer) : []);

        /// <summary>
        /// What <paramref name="name"/> - <c>Equals</c>, <c>GetHashCode</c> or <c>ToString</c> - runs on a value of <paramref name="held"/>, wherever a member no code writes runs it, by its ids: the type's own, by a comparer as
        /// <see cref="EqualityComparer{T}.Default"/> finds it (<see cref="CSharpBases.EqualsOf"/>) - as a record, a tuple and an anonymous type compare what they hold -, and else the override of <see cref="object"/>'s, which a structure that says nothing of it, and a nullable, call; of a structure that has none, what stands in for it (<see cref="CodeGraphGeneratedMember.Standing"/>), which leads
        /// to what each value it holds runs (<see cref="StructureReads"/>); of a nullable, of what that is one of; and of a tuple or an anonymous type, of each of its parts, at any depth. None where that is code outside the
        /// repository, for the repository declares nothing it runs. The one owner of it.
        /// </summary>
        /// <param name="held">The type.</param>
        /// <param name="name">The member's name.</param>
        /// <param name="comparer">Whether <see cref="EqualityComparer{T}.Default"/> compares the value, and not a call of <see cref="object.Equals(object)"/>.</param>
        private IEnumerable<string> RunOn(ITypeSymbol held, string name, bool comparer)
        {
            var open = new Stack<(ITypeSymbol At, bool Comparer)>([(held, comparer)]);
            var met = new HashSet<(ISymbol, bool)>();

            while (open.TryPop(out var asked))
            {
                var at = asked.At;
                Work.Step();

                if (!met.Add((at.WithNullableAnnotation(NullableAnnotation.None), asked.Comparer)))
                {
                    continue;
                }

                if (CSharpBases.PartsOf(at) is { } parts)
                {
                    foreach (var part in parts)
                    {
                        // What a nullable is one of is compared as the nullable is; the parts of the others, by a comparer.
                        open.Push((part, asked.Comparer || at.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T));
                    }
                }
                else if (at is INamedTypeSymbol of && !Outside(of))
                {
                    if ((asked.Comparer && name == WellKnownMemberNames.ObjectEquals ? read.Sites.Bases.EqualsOf(of) : read.Sites.Bases.OverrideOf(of, name)) is { } ran && !Outside(ran))
                    {
                        foreach (var id in RunAs(ran))
                        {
                            yield return id;
                        }
                    }
                    else if (CSharpBases.IsComparedByWhatItHolds(of, name))
                    {
                        yield return CodeGraphGeneratedMember.Standing(IdOf(of), name);
                    }
                }
            }
        }

        /// <summary>Each edge from what stands in for the <c>Equals</c> and the <c>GetHashCode</c> of the structure <paramref name="type"/>, where it has none, to each value it holds and to what is run on that; none of any other type.</summary>
        private IEnumerable<(string From, string To)> StructureReads(INamedTypeSymbol type)
        {
            foreach (var name in new[] { WellKnownMemberNames.ObjectEquals, WellKnownMemberNames.ObjectGetHashCode })
            {
                if (!CSharpBases.IsComparedByWhatItHolds(type, name) || read.Sites.Bases.OverrideOf(type, name) is { } written && !Outside(written))
                {
                    continue;
                }

                var from = CodeGraphGeneratedMember.Standing(IdOf(type), name);

                foreach (var to in Compared(type, name, comparer: false).Distinct(StringComparer.Ordinal))
                {
                    yield return (from, to);
                }
            }
        }

        /// <summary>
        /// What <paramref name="invocation"/> runs where it calls the <c>Equals</c>, the <c>GetHashCode</c> or the <c>ToString</c> of a tuple, of an anonymous type or of a structure that has none of its own (<see cref="RunOn"/>):
        /// each reached by a reference of its own, for what the call is bound to is code outside the repository.
        /// </summary>
        private void Compares(IInvocationOperation invocation)
        {
            if (invocation is not { TargetMethod: { IsStatic: false, Name: WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode or WellKnownMemberNames.ObjectToString } called, Instance: { } on })
            {
                return;
            }

            while (on is IConversionOperation { IsImplicit: true } converted)
            {
                Work.Step();
                on = converted.Operand;
            }

            // A nullable's own is its value's; what a type writes of its own is what the call is bound to.
            if (on.Type is not { } type || !(CSharpBases.PartsOf(type) is not null || (type is INamedTypeSymbol of && !Outside(of) && CSharpBases.IsComparedByWhatItHolds(of, called.Name) && Outside(called))))
            {
                return;
            }

            Runs(invocation, called.Name, RunOn(type, called.Name, comparer: false));
        }

        /// <summary>
        /// What <paramref name="invocation"/> prints, a call of a library's that makes a text of the values it is given (<see cref="CSharpBases.IsPrinting"/>): each argument, each value listed for one that takes many, and each
        /// element of a sequence one takes.
        /// </summary>
        private void Writes(IInvocationOperation invocation)
        {
            if (!CSharpBases.IsPrinting(invocation.TargetMethod.Name) || !CSharpBases.Prints(invocation.TargetMethod, out var formatted) || !Outside(invocation.TargetMethod))
            {
                return;
            }

            // Who formats is asked, and never printed.
            foreach (var argument in invocation.Arguments.Where(argument => argument.Parameter?.Type is not { Name: "IFormatProvider" }))
            {
                Work.Step();
                var value = argument.Value;

                while (value is IConversionOperation { IsImplicit: true, OperatorMethod: null } converted)
                {
                    Work.Step();
                    value = converted.Operand;
                }

                var listed = value is IArrayCreationOperation { Initializer.ElementValues: { IsDefault: false } values } ? values.Select(Taken)
                    : value is ICollectionExpressionOperation collection ? collection.Elements.Select(element => element is ISpreadOperation spread ? spread.ElementType : Taken(element))
                    : null;

                foreach (var one in listed ?? [])
                {
                    Work.Step();
                    Prints(invocation, one, formatted);
                }

                if (listed is null)
                {
                    Prints(invocation, value.Type, formatted);

                    if (argument.Parameter?.Type is { SpecialType: not (SpecialType.System_String or SpecialType.System_Object) })
                    {
                        Prints(invocation, CSharpBases.ElementOf(value.Type), formatted);
                    }
                }
            }
        }

        /// <summary>
        /// What <paramref name="operation"/> runs to print a value of <paramref name="type"/>, which it takes for a text with no word that says so - a part of an interpolated string, a side of a concatenation, what a library's
        /// call writes: what the type says it is formatted by, where it is <paramref name="formatted"/> and code of the repository says so, and else its <c>ToString</c> (<see cref="RunOn"/>).
        /// </summary>
        private void Prints(IOperation operation, ITypeSymbol? type, bool formatted)
        {
            if (type is null)
            {
                return;
            }

            var one = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var of] } ? of : type;

            // One a library's formats is printed by what that calls, its ToString for all that is known.
            if (formatted && one is INamedTypeSymbol named && !Outside(named)
                && named.AllInterfaces.Where(face => Outside(face) && face is { Name: "IFormattable" or "ISpanFormattable", ContainingNamespace: { Name: nameof(System), ContainingNamespace.IsGlobalNamespace: true } })
                    .SelectMany(face => face.GetMembers()).Select(named.FindImplementationForInterfaceMember).Where(ran => ran is not null && !Outside(ran)).ToList() is { Count: > 0 } formats)
            {
                Reads(operation, [.. formats]);
                return;
            }

            Runs(operation, WellKnownMemberNames.ObjectToString, RunOn(type, WellKnownMemberNames.ObjectToString, comparer: false));
        }

        /// <summary>A reference of the node whose code <paramref name="operation"/> is to each of <paramref name="ids"/>, what it runs of the name <paramref name="name"/> with no symbol it is bound to that says so, that no reference of that node already reaches.</summary>
        private void Runs(IOperation operation, string name, IEnumerable<string> ids)
        {
            if (FromOf(operation.Syntax) is not { } from)
            {
                return;
            }

            List<string> run = [.. ids.Distinct(StringComparer.Ordinal)];

            if (run.Count > 0 && from == _initializer)
            {
                (_initializes.TryGetValue(from, out var known) ? known : _initializes[from] = new SortedSet<string>(StringComparer.Ordinal)).UnionWith(run);
            }

            var targets = run.Where(target => _reached.Add((from.Whole(), target))).ToList();

            if (targets.Count > 0)
            {
                _madeAt[_references.Count] = operation.Syntax;
                _references.Add(new ExtractReference(from, CodeEdgeKinds.Calls, name, LineOf(operation.Syntax)) { Targets = targets });
            }
        }

        /// <summary>The property or the field a parameter <paramref name="name"/> of <paramref name="record"/> gives a value to: the record's own, else the nearest base's that declares one, for its compiler makes none then.</summary>
        private static IEnumerable<ISymbol> ValueOf(INamedTypeSymbol record, string name)
        {
            for (var at = record; at is not null; at = at.BaseType)
            {
                Work.Step();

                if (at.GetMembers(name).Where(value => value is IPropertySymbol { IsStatic: false } or IFieldSymbol { IsStatic: false }).ToList() is { Count: > 0 } held)
                {
                    return held;
                }
            }

            return [];
        }

        /// <summary>Whether <paramref name="made"/> is a member the compiler makes of a record that runs or reads what the record declares (<see cref="RecordReads"/>), as C# names each.</summary>
        private static bool IsOfARecord(IMethodSymbol made)
            => made is { IsImplicitlyDeclared: true, ContainingType.IsRecord: true }
                && made.Name is WellKnownMemberNames.ObjectToString or Printing or WellKnownMemberNames.InequalityOperatorName or WellKnownMemberNames.EqualityOperatorName
                    or WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode or WellKnownMemberNames.DeconstructMethodName;

        /// <summary>The ids <paramref name="symbol"/> runs by where a member its compiler makes of a record runs it: such a member's own (<see cref="IsOfARecord"/>), never its type's; of any other, what it is (<see cref="OwnTargetsOf"/>).</summary>
        private IEnumerable<string> RunAs(ISymbol symbol) => symbol is IMethodSymbol made && IsOfARecord(made) ? [IdOf(made)] : OwnTargetsOf(symbol);

        /// <inheritdoc cref="CodeGraphGeneratedMember.Printing"/>
        private const string Printing = CodeGraphGeneratedMember.Printing;

        /// <summary>
        /// The nodes its reader makes of <paramref name="at"/>, a member the compiler makes of <paramref name="holder"/>: a
        /// positional record's Deconstruct, declared by the record's parameter list; none of any other.
        /// </summary>
        private IEnumerable<string> MadeNodes(ISymbol at, INamedTypeSymbol holder)
        {
            foreach (var (tree, start) in DeconstructedBy(at))
            {
                if (TreePath(tree) is { } path && declared.Of(read.Sites.Units.Of(holder), path, sourced.KeyOf(tree, start)) is { } id)
                {
                    yield return id;
                }
            }
        }

        /// <summary>The project another compiler compiles that declares <paramref name="symbol"/> (<see cref="CSharpCompiled.Across"/>); null where none does.</summary>
        private CSharpAcross? AcrossOf(ISymbol symbol) => symbol.ContainingAssembly is { } assembly ? across.GetValueOrDefault(assembly) : null;

        /// <summary>
        /// The nodes <paramref name="at"/>, a declaration of the project <paramref name="of"/> another compiler compiles, is: each
        /// its sources declare it by, as that compiler's share says where (<see cref="CSharpAcross.DeclaredAt"/>), asked once a
        /// binding; none where only what a build or a generator wrote there declares it. With them, whether it is a member
        /// that compiler makes that is its type's, as the share says (<see cref="CompilerDeclared.ItsTypes"/>).
        /// </summary>
        private (IReadOnlyList<string> Nodes, bool ItsTypes) NodesAcross(ISymbol at, CSharpAcross of)
        {
            if (_across.TryGetValue(at, out var known))
            {
                return known;
            }

            var nodes = new List<string>();

            var declares = at.GetDocumentationCommentId() is { Length: > 0 } documented ? of.DeclaredAt(documented) : CompilerDeclared.Nowhere;

            foreach (var (file, start) in declares.Spots)
            {
                Work.Step();

                if (PathOf(root, sourced.Repository, file, assemblies.Paths) is { } path && declared.Of(read.Sites.Units.Of(at), path, start) is { } id)
                {
                    nodes.Add(id);
                }
            }

            return _across[at] = (nodes, declares.ItsTypes);
        }

        /// <summary>
        /// Whether <paramref name="at"/> is a member the compiler makes of a type of the repository's that is the type's - no
        /// node of its own (<see cref="MadeNodes"/>) - and that a call makes no value of: a record's Equals, its operators, a
        /// delegate's Invoke; not a constructor - of a type another compiler compiles, as its share says
        /// (<see cref="NodesAcross"/>). The clone a <c>with</c> copies a record by, which no code names, is reached as
        /// a making by the operation alone (<see cref="Ran"/>).
        /// </summary>
        private bool IsItsTypes(ISymbol at)
            => AcrossOf(at) is { } across
                ? NodesAcross(at, across).ItsTypes
                : MadeNoValue(at) && at.ContainingType is { } holder && !Outside(holder) && !MadeNodes(at, holder).Any();

        /// <summary>
        /// The file of the repository's a declaration <paramref name="symbol"/> is bound to stands in, asked where the graph
        /// holds no node of it - its one caller asks only where <see cref="TargetsOf"/> finds none of any symbol a reference
        /// binds: a file of a project not read again whose record holds none - of a member the compiler makes, its type's,
        /// which makes it; of one a project another compiler compiles declares, that project's file, as what a generator or a build
        /// wrote there is not read through; null where it stands in none or what it declares is reached through.
        /// </summary>
        private string? UnplacedIn(ISymbol symbol)
            => Declaration(symbol) is { } across && AcrossOf(across) is { } other ? PathOf(root, other.Project, assemblies.Paths) ?? other.Project
                : Declaration(symbol) is { } at && (at.IsImplicitlyDeclared ? at.ContainingType : at) is { IsImplicitlyDeclared: false } placed && !Outside(placed)
                ? placed.Locations.Where(location => location.IsInSource).Select(location => TreePath(location.SourceTree!)).FirstOrDefault(path => path is not null)
                : null;

        /// <summary>
        /// The id of <paramref name="at"/>, a declaration only generated code declares (<see cref="Unwritten"/>), as a node of its own
        /// (<see cref="CodeNodeKinds.Generated"/>): the unit its assembly is of (<see cref="CSharpBoundUnits.Of(ISymbol)"/>), as a
        /// node's id is of one, and its definition's documentation id - of a member of a generic type, the member the generic declares,
        /// whatever type it is built with (<see cref="CSharpLibraries.Definition"/>, which an outside declaration's id reads too) -
        /// so the same wherever and in whichever project it is named. One a file keeps to itself (<c>file</c>) is named with that
        /// file, for each file of an assembly may declare one of its name. The one owner of it.
        /// </summary>
        /// <param name="at">The declaration.</param>
        /// <exception cref="InvalidOperationException">Its compiler gives it no documentation id, which it gives every type and member.</exception>
        private string IdOf(ISymbol at)
        {
            var definition = CSharpLibraries.Definition(at);

            if (definition?.GetDocumentationCommentId() is not { Length: > 0 } documented || read.Sites.Units.Of(definition) is not { Length: > 0 } unit)
            {
                throw new InvalidOperationException($"the compiler names '{at.ToDisplayString()}', a declaration only generated code declares, by no documentation id: it gives every type and member one");
            }

            for (var type = definition as INamedTypeSymbol ?? definition.ContainingType; type is not null; type = type.ContainingType)
            {
                if (type.IsFileLocal && type.DeclaringSyntaxReferences is [var part, ..])
                {
                    return CodeGraphGeneratedMember.Of(unit, $"{documented}@{CSharpBinder.NameOf(root, part.SyntaxTree.FilePath, assemblies.Paths)}");
                }
            }

            return CodeGraphGeneratedMember.Of(unit, documented);
        }

        /// <summary>
        /// Whether <paramref name="at"/>, a declaration, is declared by what a generator or a build wrote alone - no part of it,
        /// a partial one's every part, by a file of the repository (<see cref="TreePath"/>).
        /// </summary>
        private bool Generated(ISymbol at)
            => at.DeclaringSyntaxReferences.Length > 0 && PartsOf(at).All(part => part.DeclaringSyntaxReferences.All(reference => TreePath(reference.SyntaxTree) is null));

        /// <summary>
        /// Whether <paramref name="at"/>, a declaration, is one no file of the repository's writes: what a generator or a build wrote
        /// alone declares it (<see cref="Generated"/>), or its compiler makes it of a type declared so - a record's
        /// <c>ToString</c>, a constructor of a class that writes none. Not a node, a member its compiler makes of one, or code outside the
        /// repository.
        /// </summary>
        private bool Unwritten(ISymbol at)
            => at.IsImplicitlyDeclared && at is not ITypeSymbol && at.ContainingType is { } holder ? Generated(holder) : Generated(at);

        /// <summary>
        /// What the first use of <paramref name="type"/> runs of its declaration - each static constructor written -, whatever
        /// uses it first: a <c>new</c>, a static member. A static member's initializer is what the member holds, which what
        /// reads it meets. The one owner of it, for a type written or one only generated code declares, of this compilation or
        /// another's.
        /// </summary>
        private static IEnumerable<ISymbol> FirstUse(INamedTypeSymbol type)
            => type.StaticConstructors.Where(constructor => !constructor.IsImplicitlyDeclared);

        /// <summary>
        /// What making a value of <paramref name="type"/> by its head runs - by the constructor its compiler makes, or its primary
        /// constructor, whose code no body holds: each instance member's initializer, and each constructor of its base it may
        /// chain to, which no code says (<see cref="Chainable"/>).
        /// </summary>
        private IEnumerable<ISymbol> Making(INamedTypeSymbol type) => [.. InitializationOf(type).Members, .. Chainable(type)];

        /// <summary>
        /// What a written constructor <paramref name="constructor"/> runs before its own code: each instance member's
        /// initializer of its type - none where it hands its making to another of its own (<see cref="Hands"/>), which runs
        /// them. The base's constructor it chains to is a call its compiler puts in its body, read as its code is.
        /// </summary>
        private IReadOnlyList<ISymbol> Before(IMethodSymbol constructor) => Hands(constructor) ? [] : InitializationOf(constructor.ContainingType).Members;

        /// <summary>
        /// The instance members of <paramref name="type"/> whose declaration gives an initializer, which each constructor of it that
        /// hands its making to no other runs before its own code, told once a type; and the id of that initialization as a whole, where several
        /// such constructors run several things - what it runs is said once, from that id, and each constructor names it by one
        /// edge, never each constructor each member - or where a generator adds one to a type written code declares a part of, whose
        /// own code may invoke what a member holds, which that member's initializer never does
        /// (<see cref="CodeGraphGeneratedMember.IsInitialization"/>). Null where one constructor, or one thing, makes the edges as few already.
        /// </summary>
        private (string? Id, IReadOnlyList<ISymbol> Members) InitializationOf(INamedTypeSymbol type)
        {
            return once.Initializations(type.OriginalDefinition, Told);

            (string? Id, IReadOnlyList<ISymbol> Members) Told(INamedTypeSymbol type)
            {
                var members = Work.Each(Initialized(type)).ToList();

                // Each interface, and the base, a constructor of a type only generated code declares names besides (Makings).
                var runs = members.Count + (Unwritten(type) ? type.Interfaces.Length + 1 : 0);
                var whole = runs > 1 && Work.Each(type.InstanceConstructors).Count(constructor => !IsCopy(constructor) && !Hands(constructor)) > 1;
                var added = members.Count > 0 && !Unwritten(type)
                    && Work.Each(type.InstanceConstructors).Any(constructor => !constructor.IsImplicitlyDeclared && !IsCopy(constructor) && !Hands(constructor) && Unwritten(constructor));
                return (whole || added ? CodeGraphGeneratedMember.Initialization(IdOf(type)) : null, members);
            }
        }

        /// <summary>Whether <paramref name="constructor"/> hands its making to another of its own (<c>this(...)</c>), which runs what making one runs.</summary>
        private static bool Hands(IMethodSymbol constructor)
            => constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is ConstructorDeclarationSyntax { Initializer: { } said } && said.ThisOrBaseKeyword.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.ThisKeyword));

        /// <summary>The property or event <paramref name="symbol"/> is an accessor of, as a use of either names it; itself where it is no accessor.</summary>
        private static ISymbol Accessed(ISymbol symbol)
            => symbol is IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise, AssociatedSymbol: { } associated }
                ? associated
                : symbol;

        /// <summary>
        /// The declaration <paramref name="symbol"/> is of: a reduced extension's own method, an accessor's property or event (<see cref="Accessed"/>),
        /// the property or event whose field the compiler makes (<c>field</c>), a tuple's element by whatever name the code
        /// gives it - <c>(Type Type, int N)</c>'s <c>Type</c> - the tuple's own field it stands for (Roslyn's
        /// <c>IFieldSymbol.CorrespondingTupleField</c>: <c>Item1</c>, a field of <c>System.ValueTuple</c>'s, code outside the
        /// repository, which a compiler may place where the name is written), a constructed generic's definition, an array's
        /// or a pointer's element, an alias's target; null where it is no declaration the graph holds or counts.
        /// </summary>
        private static ISymbol? Declaration(ISymbol symbol)
        {
            var at = symbol switch
            {
                IAliasSymbol alias => alias.Target,
                IFieldSymbol { CorrespondingTupleField: { } element } => element,
                IMethodSymbol { ReducedFrom: { } reduced } => reduced,
                IFieldSymbol { IsImplicitlyDeclared: true, AssociatedSymbol: { } associated } => associated,
                _ => Accessed(symbol),
            };

            while (at is IArrayTypeSymbol or IPointerTypeSymbol)
            {
                at = at is IArrayTypeSymbol array ? array.ElementType : ((IPointerTypeSymbol)at).PointedAtType;
            }

            return at is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ILabelSymbol or IDiscardSymbol or ITypeParameterSymbol or INamespaceSymbol
                or IPreprocessingSymbol or IDynamicTypeSymbol or IErrorTypeSymbol or IFunctionPointerTypeSymbol or IMethodSymbol { MethodKind: MethodKind.AnonymousFunction }
                ? null
                : at.OriginalDefinition;
        }

        /// <summary>
        /// The nodes of the repository that declare <paramref name="at"/>, each once, in the order its parts are met: each part's
        /// declaration a file the graph links holds. Told once a declaration for the compilation, so however many references name
        /// a type of many parts, its parts are gone through once, and each reference costs the nodes it names. A member the
        /// compiler makes is declared by no syntax of its own: the syntax the compiler says declares it - a positional record's,
        /// a delegate's - declares the type that makes it, which is found as its holder's (<see cref="TargetsOf"/>): none here.
        /// A local function's are kept by this binding alone (<see cref="_locals"/>).
        /// </summary>
        private IReadOnlyList<string> DeclaredBy(ISymbol at)
        {
            if (at is IMethodSymbol { MethodKind: MethodKind.LocalFunction })
            {
                return _locals.TryGetValue(at, out var known) ? known : _locals[at] = Told(at);
            }

            return once.Declares(at, Told);

            IReadOnlyList<string> Told(ISymbol at)
            {
                var ids = new List<string>();
                var held = new HashSet<string>(StringComparer.Ordinal);

                foreach (var part in at.IsImplicitlyDeclared && at is not ITypeSymbol && at.ContainingType is not null ? [] : PartsOf(at))
                {
                    foreach (var reference in part.DeclaringSyntaxReferences)
                    {
                        Work.Step();

                        if (TreePath(reference.SyntaxTree) is { } path && declared.Of(read.Sites.Units.Of(part), path, sourced.KeyOf(reference.SyntaxTree, reference.Span.Start)) is { } id && held.Add(id))
                        {
                            ids.Add(id);
                        }
                    }
                }

                return ids;
            }
        }

        /// <summary>The path from the root of the file of the repository's <paramref name="tree"/> is of (<see cref="CSharpSourced"/>); null where it is of none.</summary>
        private string? TreePath(SyntaxTree tree)
        {
            if (!_paths.TryGetValue(tree, out var path))
            {
                _paths[tree] = path = sourced.PathOf(tree);
            }

            return path;
        }

        /// <summary>Each node of <paramref name="declarations"/> by its syntax's key: the first where two syntaxes stand alike.</summary>
        private static Dictionary<SyntaxKey, QualifiedName> Keyed(IReadOnlyDictionary<SyntaxNode, QualifiedName> declarations)
        {
            var keyed = new Dictionary<SyntaxKey, QualifiedName>();

            foreach (var (syntax, id) in declarations)
            {
                keyed.TryAdd(SyntaxKey.Of(syntax), id);
            }

            return keyed;
        }

        /// <summary>
        /// The node whose code <paramref name="syntax"/> is: the nearest declaration around it the file's read made a node of.
        /// Each syntax is told once, by itself where it is such a declaration, else by what its parent is told - every one met
        /// on the way up told with it - so the operations of a body, however deep the blocks they stand in, are told in work
        /// linear in the file.
        /// </summary>
        private QualifiedName? FromOf(SyntaxNode syntax)
        {
            var met = new List<SyntaxNode>();
            QualifiedName? from = null;

            for (var around = syntax; around is not null; around = around.Parent)
            {
                if (_from.TryGetValue(around, out from))
                {
                    break;
                }

                Work.Step();
                met.Add(around);

                if (_declarations.TryGetValue(SyntaxKey.Of(around), out var id))
                {
                    from = id;
                    break;
                }
            }

            foreach (var each in met)
            {
                _from[each] = from;
            }

            return from;
        }

        /// <summary>
        /// Where the compiler cannot bind <paramref name="name"/> at <paramref name="site"/>, a doubt that it cannot, in its own
        /// words, and each project of the repository its build is compiled without, with why (<see cref="Read.Without"/>): the id and message of its first error within the site; else, where it
        /// binds the name to no symbol and says why
        /// (<paramref name="told"/>'s <see cref="SymbolInfo.CandidateReason"/>) - its error lying elsewhere, as one of a call's
        /// argument lies at the argument, not at the name the call is made by - that reason. A name read off what is left of it -
        /// <c>Lib.Thing.Make</c> - is in error where what is left of it is (<see cref="Qualified"/>): its first error there is the
        /// name's, as a qualifier the compiler cannot bind lies before the name read off it. None where it says no reason - it
        /// binds the name to no symbol by design, as a <c>new()</c> of a type parameter - or binds a method group, whose members
        /// the name is read as (<see cref="Meant"/>), or binds the name while the code runs, a dynamic call's own doubt
        /// (<see cref="Bodies"/>). The one owner of the text of code in error.
        /// </summary>
        private void CannotBind(SyntaxNode site, string name, SymbolInfo? told = null)
        {
            var why = _errors.First(Qualified(site).Span) is { } error
                ? $"{error.Id}: {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}"
                : told is { Symbol: null, CandidateReason: not (CandidateReason.None or CandidateReason.MemberGroup or CandidateReason.LateBound) and var reason } ? $"{reason}" : null;

            if (why is not null)
            {
                Doubt(site, $"the compiler cannot bind '{name}': {why}{read.Without}");
            }
        }

        /// <summary>
        /// The whole <paramref name="name"/> is read off: the member access, the qualified name or the alias's it is the right
        /// of, and so on up to the leftmost part - <c>Lib.Thing.Make</c> of <c>Make</c> - never its call's arguments; the name
        /// itself where it is read off nothing. Each part met in a step: the work is the parts' count.
        /// </summary>
        private static SyntaxNode Qualified(SyntaxNode name)
        {
            var whole = name;

            while (whole.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Name == whole,
                QualifiedNameSyntax qualified => qualified.Right == whole,
                AliasQualifiedNameSyntax aliased => aliased.Name == whole,
                _ => false,
            })
            {
                Work.Step();
                whole = whole.Parent!;
            }

            return whole;
        }

        /// <summary>
        /// A doubt at <paramref name="at"/>, in the declaration its code is part of (<see cref="ExtractDynamic.Node"/>, <see cref="FromOf"/>)
        /// - never of its line alone, which another declaration may share - at its line: once a declaration, a line and a kind,
        /// the file's read's own marks among them, which stand in their declarations alike.
        /// </summary>
        private void Doubt(SyntaxNode at, string why, string kind = CodeGraphResolverMarks.InError)
        {
            var line = LineOf(at);
            var node = FromOf(at);

            if (_doubted.Add((line, kind, node)))
            {
                _doubts.Add(new ExtractDynamic(line, why, kind) { Node = node });
            }
        }

        private int LineOf(SyntaxNode syntax) => text.LineIndex.LineAt(syntax.SpanStart);

        /// <summary>The name a reference to <paramref name="symbol"/> is said by: a constructor's its type's.</summary>
        private static string NameOf(ISymbol symbol) => symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor, ContainingType.Name: var type } ? type : symbol.Name;
    }
}

/// <summary>
/// What a reading of a C# file with its compiler (<see cref="CSharpExtractor.Read(CodeFileInput, CompilationUnitSyntax, CSharpReadSites)"/>)
/// tells its binder: the syntax each node is declared by, and the syntax each reference is made at - and what it asks the
/// compiler of a member it reads.
/// </summary>
/// <param name="model">The compiler's reading of the file.</param>
/// <param name="collections">What the classes of every file the binder reads inherit of a test framework's collection attributes, found once for them all.</param>
/// <param name="fixtures">What the classes of every file the binder reads inherit of NUnit's fixture attributes, found once for them all.</param>
/// <param name="bases">What the chains of bases of the types of every file the binder reads answer, found once for them all.</param>
/// <param name="arguments">What the attributes of every file the binder reads built on NUnit's fixture attributes give them, found once for them all.</param>
/// <param name="units">The unit of each assembly of the bind, found once for them all: what the file's ids are named under.</param>
public sealed class CSharpReadSites(SemanticModel model, CSharpInheritedAttributes collections, CSharpInheritedAttributes fixtures, CSharpBases bases, CSharpFixtureArguments arguments, CSharpBoundUnits units)
{
    /// <summary>The attributes of each declaration a data attribute is read of, by where each is written.</summary>
    private readonly Dictionary<SyntaxNode, Dictionary<TextSpan, AttributeData>> _attributes = [];

    /// <summary>The compilation the file is of.</summary>
    private readonly Compilation _compilation = model.Compilation;

    /// <summary>The file's tree.</summary>
    private readonly SyntaxTree _tree = model.SyntaxTree;

    /// <summary>The file's tree, whose text the compilation holds.</summary>
    internal SyntaxTree Tree => _tree;

    /// <summary>The compiler's reading of the file until its binding ends; null once let go (<see cref="LetGo"/>).</summary>
    private SemanticModel? _model = model;

    /// <summary>
    /// The compiler's reading of the file, the one its reading and its binding both ask, so the compiler binds each body once:
    /// asked no more once it is let go (<see cref="LetGo"/>), as another made in its place would bind the file's code again.
    /// </summary>
    internal SemanticModel Model => _model ?? throw new InvalidOperationException($"the compiler's reading of '{_tree.FilePath}' is asked after it was let go");

    /// <summary>The compilation the file is of, whether or not its reading is held.</summary>
    internal Compilation Compilation => _compilation;

    /// <summary>
    /// Lets go of the compiler's reading of the file, once its binding ends: a semantic model keeps the code of
    /// each member it binds - its bound tree, its nullable analysis, each operation asked of it - for as long as it lives, so one
    /// held for every file until a bind ends holds the bound code of every file of the bind at once, many times its source.
    /// What the reads keep past it are syntax and symbols, which the compilation holds anyway.
    /// </summary>
    internal void LetGo() => _model = null;

    /// <summary>The unit of each assembly of the bind (<see cref="CSharpBoundUnits"/>): what the file's ids, and those of the declarations it names, are named under.</summary>
    internal CSharpBoundUnits Units => units;

    /// <summary>What the classes of every file the binder reads inherit of NUnit's fixture attributes (<see cref="CSharpLibraries.FixtureAttributes"/>).</summary>
    internal CSharpInheritedAttributes Fixtures => fixtures;

    /// <summary>What the chains of bases of the types of every file the binder reads answer (<see cref="CSharpBases"/>).</summary>
    internal CSharpBases Bases => bases;

    /// <summary>What the attributes of every file the binder reads built on NUnit's fixture attributes give them (<see cref="CSharpFixtureArguments"/>).</summary>
    internal CSharpFixtureArguments Arguments => arguments;

    /// <summary>The node each syntax declares, by the syntax.</summary>
    internal Dictionary<SyntaxNode, QualifiedName> Declarations { get; } = [];

    /// <summary>The syntax each reference is made at, by its place among the extract's references.</summary>
    internal Dictionary<int, SyntaxNode> References { get; } = [];

    /// <summary>Tells that <paramref name="syntax"/> declares the node <paramref name="id"/>.</summary>
    internal void Declared(SyntaxNode syntax, QualifiedName id) => Declarations.TryAdd(syntax, id);

    /// <summary>
    /// The symbols each reference no syntax names by itself is of, by its place among the extract's references: what a test's
    /// data source names - a member its framework finds by its name on a type the compiler binds, the enumerator of a type it
    /// enumerates - each bound as any reference is (<see cref="References"/> holds its site).
    /// </summary>
    internal Dictionary<int, IReadOnlyList<ISymbol>> Symbols { get; } = [];

    /// <summary>
    /// The collection each use of a test framework's collection is of (<see cref="CollectionKey"/>) - by a type the compiler
    /// binds, or by the name it reads of a constant; none where it binds or reads none - by the use's place among the
    /// extract's references: bound to each fixture its compilation defines by that key (<see cref="Collections"/>), and a use
    /// by a type none defines to the type, which the framework makes a collection of as it is.
    /// </summary>
    internal Dictionary<int, CollectionKey?> Collected { get; } = [];

    /// <summary>
    /// Each fixture node the file defines a collection by, with each key it defines it by: the collection's name as the
    /// compiler reads the constant, and the type whose definition makes it.
    /// </summary>
    internal List<(CollectionKey Key, QualifiedName Fixture)> Collections { get; } = [];

    /// <summary>The record <paramref name="with"/> makes a copy of, as the compiler binds the clone it makes it by; null where it binds none - a structure's or an anonymous object's copy runs no constructor.</summary>
    internal INamedTypeSymbol? CopyOf(WithExpressionSyntax with) => Model.GetOperation(with) is IWithOperation { CloneMethod.ContainingType: { } record } ? record : null;

    /// <summary>Tells that the reference at <paramref name="index"/> is made at <paramref name="site"/>.</summary>
    internal void Referenced(int index, SyntaxNode site) => References[index] = site;

    /// <summary>Each reference that only may be of what it is bound to, by its place among the extract's references (<see cref="ExtractReference.Perhaps"/>).</summary>
    internal HashSet<int> Perhaps { get; } = [];

    /// <summary>Tells that the reference at <paramref name="index"/>, said at <paramref name="site"/>, is of <paramref name="symbols"/> (<see cref="Symbols"/>), or only may be where <paramref name="perhaps"/> says so.</summary>
    internal void Referenced(int index, SyntaxNode site, IReadOnlyList<ISymbol> symbols, bool perhaps = false)
    {
        References[index] = site;
        Symbols[index] = symbols;

        if (perhaps)
        {
            Perhaps.Add(index);
        }
    }

    /// <summary>
    /// The data source each reference to the member a test's data attribute names is of, by its place among the extract's
    /// references: bound to what its framework finds as it runs (<see cref="CSharpDataSources"/>) once every file is read, as
    /// xUnit v3's own-type finding is each class's that runs the test, of whatever file.
    /// </summary>
    internal Dictionary<int, CSharpDataSource> Sources { get; } = [];

    /// <summary>Tells that the reference at <paramref name="index"/>, said at <paramref name="site"/>, is the member <paramref name="source"/> names (<see cref="Sources"/>), or only may be where <paramref name="perhaps"/> says so.</summary>
    internal void Referenced(int index, SyntaxNode site, CSharpDataSource source, bool perhaps)
    {
        References[index] = site;
        Sources[index] = source;

        if (perhaps)
        {
            Perhaps.Add(index);
        }
    }

    /// <summary>
    /// Each name <paramref name="attribute"/>'s arguments give a member by, as the compiler reads the attribute - the one owner's
    /// reading (<see cref="CSharpDataSource.NamesOf"/>) - with the constructor the compiler binds; none where the compiler gives
    /// no reading of it.
    /// </summary>
    internal (IReadOnlyList<CSharpDataName> Names, IMethodSymbol? Constructor, AttributeData Data)? DataNamesOf(AttributeSyntax attribute)
        => DataOf(attribute) is { } read ? ([.. CSharpDataSource.NamesOf(read, TypeOf(null, attribute), Model.Compilation, bases)], read.AttributeConstructor, read) : null;

    /// <summary>
    /// The collection <paramref name="attribute"/>, a collection attribute of a class's own, says, as the compiler reads it
    /// (<see cref="CollectionOf"/>); none where the compiler gives no reading of it, or it says none.
    /// </summary>
    internal CollectionKey? CollectionSaid(AttributeSyntax attribute) => DataOf(attribute) is { } read ? CollectionOf(read) : null;

    /// <summary>
    /// The compiler's reading of <paramref name="attribute"/>, of what it is put on: every attribute of a declaration read
    /// once, by its place; none where the compiler gives none.
    /// </summary>
    private AttributeData? DataOf(AttributeSyntax attribute)
    {
        if (attribute.Parent?.Parent is not { } owner)
        {
            return null;
        }

        if (!_attributes.TryGetValue(owner, out var said))
        {
            _attributes[owner] = said = [];

            foreach (var data in Model.GetDeclaredSymbol(owner)?.GetAttributes() ?? [])
            {
                Work.Step();

                if (data.ApplicationSyntaxReference is { } applied && applied.SyntaxTree == attribute.SyntaxTree)
                {
                    said.TryAdd(applied.Span, data);
                }
            }
        }

        return said.GetValueOrDefault(attribute.Span);
    }

    /// <summary>
    /// The collection an xUnit collection attribute says, as the compiler reads it (<paramref name="data"/>): by its type
    /// argument, else by a type it is given, else by the name it is given - xUnit v2's and v3's forms alike; none where it
    /// says none. The one reader of what a collection attribute says, of a class's own (<see cref="CollectionSaid"/>) and of
    /// those its bases give it (<see cref="InheritedCollections"/>) alike.
    /// </summary>
    internal static CollectionKey? CollectionOf(AttributeData data) => data switch
    {
        { AttributeClass: { IsGenericType: true, TypeArguments: [INamedTypeSymbol argument] } } => CollectionKey.ByType(argument),
        { ConstructorArguments: [{ Kind: TypedConstantKind.Type, Value: INamedTypeSymbol typed }] } => CollectionKey.ByType(typed),
        { ConstructorArguments: [{ Value: string name }] } => CollectionKey.ByName(name),
        _ => null,
    };

    /// <summary>
    /// Whether the type <paramref name="declared"/> declares is one its assembly gives other assemblies - public, as each
    /// type it is declared in is - as a test framework lists those of a test assembly it finds collections by.
    /// </summary>
    internal bool IsExported(BaseTypeDeclarationSyntax declared)
    {
        for (ISymbol? at = Model.GetDeclaredSymbol(declared); at is INamedTypeSymbol type; at = type.ContainingType)
        {
            if (type.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="written"/>, the first type a class's base list names, is an interface the class implements as its
    /// compiler binds it, by the kind of the type it binds it to - never by its name, which may be any. One it binds to no
    /// interface - a class, or a type it cannot find, which the compiler takes as the class's base - is the one it inherits.
    /// </summary>
    internal bool IsInterface(TypeSyntax written) => Model.GetTypeInfo(written).Type is { TypeKind: TypeKind.Interface };

    /// <summary>The text <paramref name="expression"/> is as the compiler reads its constant; none where it is no constant text.</summary>
    internal string? Constant(ExpressionSyntax expression) => Model.GetConstantValue(expression) is { HasValue: true, Value: string text } ? text : null;

    /// <summary>
    /// The xUnit collections the class <paramref name="declared"/> declares is in by its bases alone, as reflection gives the
    /// framework a class's attributes (<see cref="CSharpInheritedAttributes"/>), each as the one reader reads what it says
    /// (<see cref="CollectionOf"/>); none of a part of a class but its first, whose reading says them once for every part.
    /// </summary>
    internal IReadOnlyList<CollectionKey> InheritedCollections(BaseTypeDeclarationSyntax declared)
    {
        if (Model.GetDeclaredSymbol(declared) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type
            || type.DeclaringSyntaxReferences is not [var first, ..] || first.SyntaxTree != declared.SyntaxTree || first.Span != declared.Span)
        {
            return [];
        }

        var found = new List<CollectionKey>();

        foreach (var data in collections.Of(type))
        {
            Work.Step();

            if (CollectionOf(data) is { } said)
            {
                found.Add(said);
            }
        }

        return found;
    }

    /// <summary>The type the compiler binds <paramref name="written"/> to; where none is written, the type declaring <paramref name="at"/>.</summary>
    internal INamedTypeSymbol? TypeOf(TypeSyntax? written, SyntaxNode at)
        => written is not null ? Model.GetSymbolInfo(written).Symbol as INamedTypeSymbol
            : at.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault() is { } declared ? Model.GetDeclaredSymbol(declared) : null;

    /// <summary>
    /// The fields, properties and methods named <paramref name="name"/> of <paramref name="type"/> and of each type it is built
    /// on - where a test framework whose rule, or the release of it the build references, is not read
    /// (<see cref="CSharpLibraries.DataSources"/>, <see cref="CSharpLibraries.DataLines"/>) may find a data source's member by
    /// its name as it runs, and what one names beside its cases; none of no type. Read through the one fold of a chain the
    /// binder keeps (<see cref="CSharpBases.MembersNamed"/>).
    /// </summary>
    internal IReadOnlyList<ISymbol> MembersNamed(INamedTypeSymbol? type, string name) => bases.MembersNamed(type, name);

    /// <summary>
    /// What a test framework runs to enumerate the cases of <paramref name="type"/>: the member that implements, for it, each
    /// <c>GetEnumerator</c> or <c>GetAsyncEnumerator</c> of the enumerable interfaces it has; none of no type.
    /// </summary>
    internal static IReadOnlyList<ISymbol> Enumerators(INamedTypeSymbol? type)
        => type is null ? []
            : [.. type.AllInterfaces
                .Where(face => face.SpecialType == SpecialType.System_Collections_IEnumerable || face.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T || CSharpLibraries.IdOf(face.OriginalDefinition) == CSharpLibraries.AsyncSequenceType)
                .SelectMany(face => face.GetMembers())
                .Where(member => member.Name is WellKnownMemberNames.GetEnumeratorMethodName or WellKnownMemberNames.GetAsyncEnumeratorMethodName)
                .Select(type.FindImplementationForInterfaceMember)
                .OfType<ISymbol>()
                .Distinct(SymbolEqualityComparer.Default)];

    /// <summary>
    /// Whether what <paramref name="typed"/> is of - a type as written, or the value an expression is - may hold a delegate, as
    /// the compiler binds its type (<see cref="HoldsDelegate"/>): never by the name it is written with, so a delegate type
    /// another file declares, one an alias names, and a class whose name a delegate of the base library has are each what
    /// they are.
    /// </summary>
    internal bool IsDelegate(SyntaxNode typed) => HoldsDelegate(Model.GetTypeInfo(typed).Type);

    /// <summary>
    /// Whether a value of <paramref name="type"/> may be a delegate: a delegate type, <c>Delegate</c> or <c>MulticastDelegate</c>
    /// themselves, or a type parameter a constraint of which is one of those - each constraint looked at once, as C# allows
    /// no cycle of them.
    /// </summary>
    private static bool HoldsDelegate(ITypeSymbol? type) => type switch
    {
        { TypeKind: TypeKind.Delegate } or { SpecialType: SpecialType.System_Delegate or SpecialType.System_MulticastDelegate } => true,
        ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(HoldsDelegate),
        _ => false,
    };

    /// <summary>Whether the member <paramref name="member"/> declares is run by code outside the repository whatever names it (<see cref="CSharpBinder.RunsByContract"/>).</summary>
    internal bool RunsByContract(MemberDeclarationSyntax member) => CSharpBinder.RunsByContract(Model.GetDeclaredSymbol(member), bases);

    /// <summary>Whether <paramref name="attribute"/> is of a class the repository declares, by a constructor its compiler binds: a making of a value of it, given its arguments.</summary>
    internal bool MakesAttribute(AttributeSyntax attribute) => Model.GetSymbolInfo(attribute).Symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } made && !CSharpBinder.Outside(made);
}

/// <summary>
/// What a test framework's collection is said by: a type the compiler binds - its definition, so each construction of it is
/// the one collection - or a name the compiler reads of a constant. The one key a use of a collection and the fixtures its
/// compilation defines are joined by (<see cref="CSharpReadSites.Collected"/>, <see cref="CSharpReadSites.Collections"/>).
/// </summary>
internal sealed record CollectionKey
{
    private CollectionKey(INamedTypeSymbol? type, string? name)
    {
        Type = type;
        Name = name;
    }

    /// <summary>The type's definition it is said by; none where it is said by a name.</summary>
    public INamedTypeSymbol? Type { get; }

    /// <summary>The name it is said by, as the compiler reads the constant; none where it is said by a type.</summary>
    public string? Name { get; }

    /// <summary>The collection <paramref name="type"/> says: its definition's.</summary>
    public static CollectionKey ByType(INamedTypeSymbol type) => new(type.OriginalDefinition, null);

    /// <summary>The collection named <paramref name="name"/>.</summary>
    public static CollectionKey ByName(string name) => new(null, name);

    /// <inheritdoc/>
    public bool Equals(CollectionKey? other)
        => other is not null && SymbolEqualityComparer.Default.Equals(Type, other.Type) && string.Equals(Name, other.Name, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode()
        => HashCode.Combine(Type is null ? 0 : SymbolEqualityComparer.Default.GetHashCode(Type), Name is null ? 0 : StringComparer.Ordinal.GetHashCode(Name));
}

